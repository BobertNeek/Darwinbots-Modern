use crate::{LegacyDna, OrganismId};
use serde::{Deserialize, Serialize};
use std::collections::{BTreeMap, BTreeSet};
use std::sync::Arc;

#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash, PartialOrd, Ord, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum MilestoneKind {
    ConditionalRepro,
    EnergyPredation,
    BodyPredation,
    ConspecRecognition,
    TieFormation,
    ViralPayload,
    ArmorOrSlime,
    MutationDivergence,
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
pub struct LineageMilestone {
    pub id: u64,
    pub tick: u64,
    pub lineage_id: u64,
    pub parent_lineage_id: Option<u64>,
    pub species_name: String,
    pub organism: OrganismId,
    pub kind: MilestoneKind,
    pub description: String,
    pub mutation_count: u64,
    pub dna_length: usize,
    pub has_checkpoint: bool,
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
pub struct LineageTreeNode {
    pub lineage_id: u64,
    pub parent_lineage_id: Option<u64>,
    pub species_name: String,
    pub first_tick: u64,
    pub living_count: usize,
    pub max_mutations: u64,
    pub sample_dna_length: usize,
    pub milestones: Vec<MilestoneKind>,
}

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
pub struct LineageObservatory {
    next_milestone_id: u64,
    discovered: BTreeSet<(u64, MilestoneKind)>,
    divergence_step: BTreeMap<u64, u64>,
    milestones: Vec<LineageMilestone>,
    #[serde(skip)]
    checkpoints: BTreeMap<u64, Arc<[u8]>>,
    lineage_parents: BTreeMap<u64, Option<u64>>,
    lineage_first_tick: BTreeMap<u64, u64>,
    lineage_species: BTreeMap<u64, String>,
    max_checkpoints: usize,
}

impl LineageObservatory {
    pub fn new() -> Self {
        Self {
            next_milestone_id: 1,
            max_checkpoints: 24,
            ..Self::default()
        }
    }

    pub fn clear(&mut self) {
        self.next_milestone_id = 1;
        self.discovered.clear();
        self.divergence_step.clear();
        self.milestones.clear();
        self.checkpoints.clear();
        self.lineage_parents.clear();
        self.lineage_first_tick.clear();
        self.lineage_species.clear();
    }

    pub fn milestones(&self) -> &[LineageMilestone] {
        &self.milestones
    }

    pub fn checkpoint(&self, milestone_id: u64) -> Option<&[u8]> {
        self.checkpoints.get(&milestone_id).map(AsRef::as_ref)
    }

    pub fn attach_checkpoint(&mut self, milestone_id: u64, bytes: Vec<u8>) {
        self.attach_shared_checkpoint(milestone_id, bytes.into());
    }

    pub(crate) fn attach_shared_checkpoint(&mut self, milestone_id: u64, bytes: Arc<[u8]>) {
        if let Some(m) = self.milestones.iter_mut().find(|item| item.id == milestone_id) {
            m.has_checkpoint = true;
            self.checkpoints.insert(milestone_id, bytes);
            let limit = self.max_checkpoints.max(4);
            while self.checkpoints.len() > limit {
                if let Some((&oldest_id, _)) = self.checkpoints.iter().next() {
                    self.checkpoints.remove(&oldest_id);
                    if let Some(old) = self.milestones.iter_mut().find(|item| item.id == oldest_id)
                    {
                        old.has_checkpoint = false;
                    }
                } else {
                    break;
                }
            }
        }
    }

    // A rewind starts a new branch. Observations from the discarded branch must not
    // suppress discoveries or supply parents for IDs the restored pond will reuse.
    pub(crate) fn rewind_to(&mut self, tick: u64) {
        self.milestones.retain(|m| m.tick <= tick);
        self.lineage_first_tick.retain(|_, first| *first <= tick);
        self.lineage_species
            .retain(|id, _| self.lineage_first_tick.contains_key(id));
        self.lineage_parents
            .retain(|id, _| self.lineage_first_tick.contains_key(id));
        let mut retained = BTreeSet::new();
        self.discovered.clear();
        self.divergence_step.clear();
        for m in &self.milestones {
            retained.insert(m.id);
            if m.kind == MilestoneKind::MutationDivergence {
                self.divergence_step
                    .insert(m.lineage_id, m.mutation_count / 10);
            } else {
                self.discovered.insert((m.lineage_id, m.kind));
            }
        }
        self.checkpoints.retain(|id, _| retained.contains(id));
    }

    pub(crate) fn parent(&self, lineage_id: u64) -> Option<u64> {
        self.lineage_parents.get(&lineage_id).copied().flatten()
    }

    pub fn register_lineage(
        &mut self,
        lineage_id: u64,
        parent_lineage_id: Option<u64>,
        species_name: &str,
        tick: u64,
    ) {
        self.lineage_parents
            .entry(lineage_id)
            .or_insert(parent_lineage_id);
        self.lineage_first_tick.entry(lineage_id).or_insert(tick);
        self.lineage_species
            .entry(lineage_id)
            .or_insert_with(|| species_name.to_owned());
    }

    /// Inspects a newly mutated or living genome and returns any newly unlocked milestone IDs.
    #[allow(clippy::too_many_arguments)]
    pub fn evaluate_organism(
        &mut self,
        tick: u64,
        lineage_id: u64,
        parent_lineage_id: Option<u64>,
        species_name: &str,
        organism: OrganismId,
        dna: &LegacyDna,
        mutation_count: u64,
    ) -> Vec<u64> {
        self.register_lineage(lineage_id, parent_lineage_id, species_name, tick);
        let dna_len = dna.blocks().len();
        let traits = detect_dna_traits(dna);
        let mut unlocked = Vec::new();

        let candidates: [(bool, MilestoneKind, &str); 7] = [
            (
                traits.conditional_repro,
                MilestoneKind::ConditionalRepro,
                "evolved conditional .repro",
            ),
            (
                traits.energy_predation,
                MilestoneKind::EnergyPredation,
                "emerged as a -1 .shoot energy predator",
            ),
            (
                traits.body_predation,
                MilestoneKind::BodyPredation,
                "evolved -6 .shoot body feeding",
            ),
            (
                traits.conspec_recognition,
                MilestoneKind::ConspecRecognition,
                "acquired conspec recognition",
            ),
            (
                traits.tie_formation,
                MilestoneKind::TieFormation,
                "evolved .tie attachment",
            ),
            (
                traits.viral_payload,
                MilestoneKind::ViralPayload,
                "evolved viral synthesis (.mkvirus/.vshoot)",
            ),
            (
                traits.armor_or_slime,
                MilestoneKind::ArmorOrSlime,
                "evolved .shell/.slime defense",
            ),
        ];

        for (present, kind, phrase) in candidates {
            if present && self.discovered.insert((lineage_id, kind)) {
                let id = self.push_milestone(
                    tick,
                    lineage_id,
                    parent_lineage_id,
                    species_name,
                    organism,
                    kind,
                    format!("Tick {tick}: Lineage #{lineage_id} ({species_name}) {phrase}"),
                    mutation_count,
                    dna_len,
                );
                unlocked.push(id);
            }
        }

        // Bookmark major mutation divergence steps (every 10 accumulated mutations per lineage).
        let step = mutation_count / 10;
        let last_step = self.divergence_step.get(&lineage_id).copied().unwrap_or(0);
        if step > last_step && step > 0 {
            self.divergence_step.insert(lineage_id, step);
            let id = self.push_milestone(
                tick,
                lineage_id,
                parent_lineage_id,
                species_name,
                organism,
                MilestoneKind::MutationDivergence,
                format!(
                    "Tick {tick}: Lineage #{lineage_id} ({species_name}) reached {mutation_count} accumulated mutations"
                ),
                mutation_count,
                dna_len,
            );
            unlocked.push(id);
        }

        unlocked
    }

    #[allow(clippy::too_many_arguments)]
    fn push_milestone(
        &mut self,
        tick: u64,
        lineage_id: u64,
        parent_lineage_id: Option<u64>,
        species_name: &str,
        organism: OrganismId,
        kind: MilestoneKind,
        description: String,
        mutation_count: u64,
        dna_length: usize,
    ) -> u64 {
        let id = self.next_milestone_id;
        self.next_milestone_id = self.next_milestone_id.saturating_add(1);
        self.milestones.push(LineageMilestone {
            id,
            tick,
            lineage_id,
            parent_lineage_id,
            species_name: species_name.to_owned(),
            organism,
            kind,
            description,
            mutation_count,
            dna_length,
            has_checkpoint: false,
        });
        id
    }

    pub fn build_tree<'a, I>(&self, living: I) -> Vec<LineageTreeNode>
    where
        I: IntoIterator<Item = (u64, Option<u64>, &'a str, u64, usize)>,
    {
        let mut nodes: BTreeMap<u64, LineageTreeNode> = BTreeMap::new();
        for (&lineage_id, &parent) in &self.lineage_parents {
            nodes.insert(
                lineage_id,
                LineageTreeNode {
                    lineage_id,
                    parent_lineage_id: parent,
                    species_name: self
                        .lineage_species
                        .get(&lineage_id)
                        .cloned()
                        .unwrap_or_else(|| format!("Lineage #{lineage_id}")),
                    first_tick: self
                        .lineage_first_tick
                        .get(&lineage_id)
                        .copied()
                        .unwrap_or(0),
                    living_count: 0,
                    max_mutations: 0,
                    sample_dna_length: 0,
                    milestones: Vec::new(),
                },
            );
        }

        for (lineage_id, parent, species_name, mutations, dna_len) in living {
            let entry = nodes.entry(lineage_id).or_insert_with(|| LineageTreeNode {
                lineage_id,
                parent_lineage_id: parent,
                species_name: species_name.to_owned(),
                first_tick: 0,
                living_count: 0,
                max_mutations: 0,
                sample_dna_length: dna_len,
                milestones: Vec::new(),
            });
            entry.living_count += 1;
            entry.max_mutations = entry.max_mutations.max(mutations);
            entry.sample_dna_length = dna_len;
        }

        for milestone in &self.milestones {
            if let Some(node) = nodes.get_mut(&milestone.lineage_id)
                && !node.milestones.contains(&milestone.kind)
            {
                node.milestones.push(milestone.kind);
            }
        }

        nodes.into_values().collect()
    }
}

#[derive(Default)]
struct DnaTraits {
    conditional_repro: bool,
    energy_predation: bool,
    body_predation: bool,
    conspec_recognition: bool,
    tie_formation: bool,
    viral_payload: bool,
    armor_or_slime: bool,
}

fn detect_dna_traits(dna: &LegacyDna) -> DnaTraits {
    use crate::{TokenClass, sysvar_address};
    let blocks = dna.blocks();
    let mut traits = DnaTraits::default();

    let repro = sysvar_address("repro").unwrap_or(300);
    let mrepro = sysvar_address("mrepro").unwrap_or(301);
    let sexrepro = sysvar_address("sexrepro").unwrap_or(302);
    let shoot = sysvar_address("shoot").unwrap_or(7);
    let refeye = sysvar_address("refeye").unwrap_or(695);
    let myeye = sysvar_address("myeye").unwrap_or(711);
    let out1 = sysvar_address("out1").unwrap_or(800);
    let in1 = sysvar_address("in1").unwrap_or(810);
    let tie = sysvar_address("tie").unwrap_or(330);
    let tieloc = sysvar_address("tieloc").unwrap_or(452);
    let mkvirus = sysvar_address("mkvirus").unwrap_or(335);
    let vshoot = sysvar_address("vshoot").unwrap_or(338);
    let mkshell = sysvar_address("mkshell").unwrap_or(822);
    let mkslime = sysvar_address("mkslime").unwrap_or(823);

    let mut has_cond = false;
    let mut has_repro = false;
    let mut has_shoot = false;
    let mut has_neg1 = false;
    let mut has_neg6 = false;
    let mut has_refeye = false;
    let mut has_myeye = false;
    let mut has_in1 = false;
    let mut has_out1 = false;
    let mut has_mkvirus = false;
    let mut has_vshoot = false;

    for block in blocks {
        let v = block.value;
        match block.class {
            TokenClass::Flow if v == 1 => has_cond = true,
            TokenClass::Number => {
                if v == -1 {
                    has_neg1 = true;
                } else if v == -6 {
                    has_neg6 = true;
                } else if v == repro || v == mrepro || v == sexrepro {
                    has_repro = true;
                } else if v == shoot {
                    has_shoot = true;
                } else if v == refeye {
                    has_refeye = true;
                } else if v == myeye {
                    has_myeye = true;
                } else if v == out1 {
                    has_out1 = true;
                } else if v == in1 {
                    has_in1 = true;
                } else if v == tie || v == tieloc {
                    traits.tie_formation = true;
                } else if v == mkvirus {
                    has_mkvirus = true;
                } else if v == vshoot {
                    has_vshoot = true;
                } else if v == mkshell || v == mkslime {
                    traits.armor_or_slime = true;
                }
            }
            TokenClass::Dereference => {
                if v == refeye {
                    has_refeye = true;
                } else if v == myeye {
                    has_myeye = true;
                } else if v == out1 {
                    has_out1 = true;
                } else if v == in1 {
                    has_in1 = true;
                }
            }
            _ => {}
        }
    }

    traits.conditional_repro = has_cond && has_repro;
    traits.energy_predation = has_shoot && has_neg1;
    traits.body_predation = has_shoot && has_neg6;
    traits.conspec_recognition = (has_refeye && has_myeye) || (has_in1 && has_out1);
    traits.viral_payload = has_mkvirus && has_vshoot;
    traits
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn sibling_discoveries_share_a_checkpoint_and_rewind_reopens_future_traits() {
        let mut obs = LineageObservatory::new();
        let dna = LegacyDna::parse(
            "cond\n*.nrg 4000 >\nstart\n40 .repro store\nstop\nend",
        )
        .unwrap();
        let cell = OrganismId::new(3, 1);
        let ids = obs.evaluate_organism(20, 3, None, "A", cell, &dna, 12);
        assert!(ids.len() >= 2);
        let bytes: Arc<[u8]> = vec![1, 2, 3].into();
        for id in &ids {
            obs.attach_shared_checkpoint(*id, bytes.clone());
        }
        let fork = obs.clone();
        assert!(Arc::ptr_eq(&obs.checkpoints[&ids[0]], &fork.checkpoints[&ids[1]]));
        let later = obs.evaluate_organism(40, 4, Some(3), "B", cell, &dna, 22);
        obs.attach_checkpoint(later[0], vec![4]);
        assert_eq!(obs.parent(4), Some(3));
        obs.rewind_to(20);
        assert_eq!(obs.parent(4), None);
        assert!(obs.checkpoint(later[0]).is_none());
        assert!(obs.checkpoint(ids[0]).is_some());
        assert!(obs.evaluate_organism(40, 3, None, "A", cell, &dna, 12).is_empty());
        assert_eq!(obs.evaluate_organism(40, 4, Some(3), "C", cell, &dna, 22).len(), later.len());
        assert_eq!(obs.build_tree([]).last().unwrap().species_name, "C");
    }

    #[test]
    fn detects_evolutionary_milestones_and_stores_checkpoints() {
        let mut obs = LineageObservatory::new();
        let dna = LegacyDna::parse(
            "cond\n*.nrg 4000 >\nstart\n40 .repro store\nstop\ncond\n*.eye5 30 >\n*.refeye *.myeye !=\nstart\n-1 .shoot store\nstop\nend",
        )
        .unwrap();
        let ids = obs.evaluate_organism(
            42_100,
            4,
            Some(1),
            "Zerobot-Alpha",
            OrganismId::new(3, 1),
            &dna,
            12,
        );
        assert!(ids.len() >= 4);
        assert!(
            obs.milestones()
                .iter()
                .any(|m| m.kind == MilestoneKind::ConditionalRepro)
        );
        assert!(
            obs.milestones()
                .iter()
                .any(|m| m.kind == MilestoneKind::EnergyPredation)
        );
        assert!(
            obs.milestones()
                .iter()
                .any(|m| m.kind == MilestoneKind::ConspecRecognition)
        );
        assert!(
            obs.milestones()
                .iter()
                .any(|m| m.kind == MilestoneKind::MutationDivergence)
        );

        let first_id = ids[0];
        obs.attach_checkpoint(first_id, b"DB3S_MOCK".to_vec());
        assert_eq!(obs.checkpoint(first_id), Some(b"DB3S_MOCK".as_slice()));

        // Re-evaluating the same lineage at the same mutation step does not duplicate bookmarks.
        let again = obs.evaluate_organism(
            42_101,
            4,
            Some(1),
            "Zerobot-Alpha",
            OrganismId::new(3, 1),
            &dna,
            12,
        );
        assert!(again.is_empty());
    }
}
