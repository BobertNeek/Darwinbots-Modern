//! On-demand, same-cut comparison of the live primary parent’s canonical DNA.
use super::*;
use crate::dna_tokens::{DnaBlock, block_token};

const MAX_ALIGNMENT_CELLS: usize = 65_536;
const MAX_SHOWN_CHANGES: usize = 12;

#[derive(Serialize)]
#[serde(tag = "status", rename_all = "snake_case")]
pub(crate) enum DnaParentComparison {
    Unavailable,
    CellUnavailable,
    NoParent,
    ParentUnavailable,
    Compared {
        cycle: i32,
        child: DnaActor,
        parent: DnaActor,
        child_blocks: usize,
        parent_blocks: usize,
        difference: DnaDifference,
    },
}

#[derive(Serialize)]
pub(crate) struct DnaActor {
    slot: u32,
    generation: u32,
    absolute_id: u64,
    simulation_id: u64,
}

impl DnaActor {
    fn from_robot(id: OrganismId, robot: &RobotState) -> Self {
        Self {
            slot: id.slot(),
            generation: id.generation(),
            absolute_id: robot.identity.absolute_id,
            simulation_id: robot.identity.simulation_id,
        }
    }
}

#[derive(Serialize)]
#[serde(tag = "kind", rename_all = "snake_case")]
pub(crate) enum DnaDifference {
    Same,
    TooLarge {
        first_different_block: usize,
    },
    Aligned {
        total_changes: usize,
        shown: Vec<DnaChange>,
    },
}

#[derive(Serialize)]
#[serde(tag = "operation", rename_all = "snake_case")]
pub(crate) enum DnaChange {
    Added { child: DnaWordAt },
    Removed { parent: DnaWordAt },
    Changed { parent: DnaWordAt, child: DnaWordAt },
}

#[derive(Serialize)]
pub(crate) struct DnaWordAt {
    block: usize,
    word: DnaBlock,
    label: String,
}

impl DnaWordAt {
    fn at(index: usize, word: DnaBlock) -> Self {
        Self {
            block: index + 1,
            word,
            label: match word.class {
                TokenClass::Number => word.value.to_string(),
                TokenClass::Dereference => format!("*{}", word.value),
                _ => block_token(word)
                    .map(str::to_owned)
                    .unwrap_or_else(|| format!("{:?} {}", word.class, word.value)),
            },
        }
    }
}

impl Engine {
    pub(crate) fn compare_live_parent_dna(
        &self,
        id: OrganismId,
        absolute_id: u64,
        simulation_id: u64,
    ) -> DnaParentComparison {
        use DnaParentComparison::*;
        let Some(cycle) = self.native_cycle else {
            return Unavailable;
        };
        let Ok(child) = self.slots.get(id) else {
            return CellUnavailable;
        };
        if !eligible(child)
            || absolute_id == 0
            || (child.identity.absolute_id, child.identity.simulation_id)
                != (absolute_id, simulation_id)
        {
            return CellUnavailable;
        }

        let recorded_absolute = child.identity.parent_absolute_id;
        let Some(parent_id) = child.identity.parents[0] else {
            return if recorded_absolute == 0 {
                NoParent
            } else {
                ParentUnavailable
            };
        };
        // A legacy absolute number on its own can be a slot marker, and imports
        // can reuse absolute IDs. Require the exact primary key AND an unambiguous
        // recorded identity in the same simulation; never pick a replacement slot.
        let Ok(parent) = self.slots.get(parent_id) else {
            return ParentUnavailable;
        };
        if parent_id == id
            || recorded_absolute == 0
            || recorded_absolute == absolute_id
            || !eligible(parent)
            || (parent.identity.absolute_id, parent.identity.simulation_id)
                != (recorded_absolute, simulation_id)
            || self
                .slots
                .iter()
                .filter(|slot| {
                    slot.organism.as_ref().is_some_and(|robot| {
                        robot.flags.exists
                            && (robot.identity.absolute_id, robot.identity.simulation_id)
                                == (recorded_absolute, simulation_id)
                    })
                })
                .take(2)
                .count()
                != 1
        {
            return ParentUnavailable;
        }

        let p = parent.program.dna.blocks();
        let c = child.program.dna.blocks();
        Compared {
            cycle,
            child: DnaActor::from_robot(id, child),
            parent: DnaActor::from_robot(parent_id, parent),
            child_blocks: c.len(),
            parent_blocks: p.len(),
            difference: compare_words(p, c),
        }
    }
}

fn eligible(robot: &RobotState) -> bool {
    robot.flags.exists && !robot.flags.hidden && !robot.flags.dead && !robot.flags.corpse
}

fn compare_words(parent: &[DnaBlock], child: &[DnaBlock]) -> DnaDifference {
    let prefix = parent.iter().zip(child).take_while(|(a, b)| a == b).count();
    if prefix == parent.len() && prefix == child.len() {
        return DnaDifference::Same;
    }
    let (p, c) = (&parent[prefix..], &child[prefix..]);
    let suffix = p
        .iter()
        .rev()
        .zip(c.iter().rev())
        .take_while(|(a, b)| a == b)
        .count();
    let (p, c) = (&p[..p.len() - suffix], &c[..c.len() - suffix]);
    // A long single insertion/removal still has an exact, cheap answer after
    // prefix/suffix trimming; build only the small displayed portion.
    if p.is_empty() {
        return DnaDifference::Aligned {
            total_changes: c.len(),
            shown: c
                .iter()
                .take(MAX_SHOWN_CHANGES)
                .enumerate()
                .map(|(i, &word)| DnaChange::Added {
                    child: DnaWordAt::at(prefix + i, word),
                })
                .collect(),
        };
    }
    if c.is_empty() {
        return DnaDifference::Aligned {
            total_changes: p.len(),
            shown: p
                .iter()
                .take(MAX_SHOWN_CHANGES)
                .enumerate()
                .map(|(i, &word)| DnaChange::Removed {
                    parent: DnaWordAt::at(prefix + i, word),
                })
                .collect(),
        };
    }
    let width = c.len() + 1;
    let count = (p.len() + 1).saturating_mul(width);
    if count > MAX_ALIGNMENT_CELLS {
        return DnaDifference::TooLarge {
            first_different_block: prefix + 1,
        };
    }

    // Exact bounded edit alignment. Ties prefer a single replacement, then a
    // removal; identical repeated words need not identify the mutation's origin.
    let mut cost = vec![0usize; count];
    let at = |i, j| i * width + j;
    for i in (0..=p.len()).rev() {
        for j in (0..=c.len()).rev() {
            cost[at(i, j)] = match (p.get(i), c.get(j)) {
                (None, _) => c.len() - j,
                (_, None) => p.len() - i,
                (Some(a), Some(b)) if a == b => cost[at(i + 1, j + 1)],
                _ => {
                    1 + cost[at(i + 1, j + 1)]
                        .min(cost[at(i + 1, j)])
                        .min(cost[at(i, j + 1)])
                }
            };
        }
    }
    let (mut i, mut j) = (0, 0);
    let mut shown = Vec::with_capacity(cost[0].min(MAX_SHOWN_CHANGES));
    while (i < p.len() || j < c.len()) && shown.len() < MAX_SHOWN_CHANGES {
        let now = cost[at(i, j)];
        if i < p.len() && j < c.len() && p[i] == c[j] {
            i += 1;
            j += 1;
        } else if i < p.len() && j < c.len() && now == cost[at(i + 1, j + 1)] + 1 {
            shown.push(DnaChange::Changed {
                parent: DnaWordAt::at(prefix + i, p[i]),
                child: DnaWordAt::at(prefix + j, c[j]),
            });
            i += 1;
            j += 1;
        } else if i < p.len() && now == cost[at(i + 1, j)] + 1 {
            shown.push(DnaChange::Removed {
                parent: DnaWordAt::at(prefix + i, p[i]),
            });
            i += 1;
        } else {
            shown.push(DnaChange::Added {
                child: DnaWordAt::at(prefix + j, c[j]),
            });
            j += 1;
        }
    }
    DnaDifference::Aligned {
        total_changes: cost[0],
        shown,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn dna_ancestry_uses_canonical_words_and_realigns_an_insertion() {
        let p =
            LegacyDna::parse("def FirstName 921\nstart 4 .FirstName store dupint stop").unwrap();
        let alias =
            LegacyDna::parse("def OtherName 921\n' new comment\nstart 4 .OtherName store dup stop")
                .unwrap();
        let c = LegacyDna::parse("start 4 921 store mod dup stop").unwrap();
        assert!(matches!(
            compare_words(p.blocks(), alias.blocks()),
            DnaDifference::Same
        ));
        let serde_json::Value::Object(row) =
            serde_json::to_value(compare_words(p.blocks(), c.blocks())).unwrap()
        else {
            panic!()
        };
        assert_eq!(row["total_changes"], 1);
        assert_eq!(row["shown"][0]["operation"], "added");
        assert_eq!(row["shown"][0]["child"]["block"], 5);
        assert_eq!(
            row["shown"][0]["child"]["word"],
            serde_json::json!({"class": "Basic", "value": 7})
        );
        assert_eq!(row["shown"][0]["child"]["label"], "mod");
        let inverse = serde_json::to_value(compare_words(c.blocks(), p.blocks())).unwrap();
        assert_eq!(inverse["shown"][0]["operation"], "removed");
        assert_eq!(inverse["shown"][0]["parent"]["block"], 5);
    }

    #[test]
    fn dna_ancestry_caps_alignment_and_shown_rows_without_guessing() {
        let word = |value| DnaBlock {
            class: TokenClass::Number,
            value,
        };
        let unrelated = compare_words(&vec![word(1); 1_000], &vec![word(2); 1_000]);
        assert!(matches!(
            unrelated,
            DnaDifference::TooLarge {
                first_different_block: 1
            }
        ));
        let pure_add = compare_words(&[], &vec![word(2); 30_000]);
        assert!(
            matches!(pure_add, DnaDifference::Aligned { total_changes: 30_000, shown } if shown.len() == MAX_SHOWN_CHANGES)
        );
        let edited =
            serde_json::to_value(compare_words(&[word(1), word(5)], &[word(2), word(5)])).unwrap();
        assert_eq!(edited["shown"][0]["operation"], "changed");
        assert_eq!(edited["shown"][0]["parent"]["word"]["value"], 1);
        assert_eq!(edited["shown"][0]["child"]["word"]["value"], 2);
    }

    #[test]
    fn dna_ancestry_requires_both_keys_and_rejects_hidden_dead_duplicate_or_replaced_parents() {
        use DnaParentComparison::*;
        let mut world = Engine::new_native(EngineConfig::testing()).unwrap();
        let p = world
            .spawn(LegacyDna::parse("start 1 stop").unwrap())
            .unwrap();
        let c = world
            .spawn(LegacyDna::parse("start 2 stop").unwrap())
            .unwrap();
        let p_abs = world.slots.get(p).unwrap().identity.absolute_id;
        let child_identity = world.slots.get(c).unwrap().identity.clone();
        let read = |world: &Engine| {
            world.compare_live_parent_dna(
                c,
                child_identity.absolute_id,
                child_identity.simulation_id,
            )
        };
        assert!(matches!(read(&world), NoParent));
        world.slots.get_mut(c).unwrap().identity.parent_absolute_id = p_abs;
        assert!(matches!(read(&world), ParentUnavailable)); // absolute ID alone is never trusted
        world.slots.get_mut(c).unwrap().identity.parents[0] = Some(p);
        let saved = crate::SaveFile::encode(&world).unwrap();
        let before = world.snapshot_publication_count();
        assert!(matches!(read(&world), Compared { .. }));
        assert_eq!(crate::SaveFile::encode(&world).unwrap(), saved);
        assert_eq!(world.snapshot_publication_count(), before);
        assert!(matches!(
            world.compare_live_parent_dna(
                c,
                child_identity.absolute_id + 1,
                child_identity.simulation_id
            ),
            CellUnavailable
        ));
        for flag in 0..3 {
            let flags = &mut world.slots.get_mut(p).unwrap().flags;
            flags.hidden = flag == 0;
            flags.dead = flag == 1;
            flags.corpse = flag == 2;
            assert!(matches!(read(&world), ParentUnavailable));
        }
        world.slots.get_mut(p).unwrap().flags.corpse = false;
        let duplicate = world
            .spawn(LegacyDna::parse("start 3 stop").unwrap())
            .unwrap();
        world.slots.get_mut(duplicate).unwrap().identity.absolute_id = p_abs;
        assert!(matches!(read(&world), ParentUnavailable));
        world.slots.get_mut(duplicate).unwrap().identity.absolute_id = p_abs + 100;
        world.slots.get_mut(c).unwrap().identity.parents[0] =
            Some(OrganismId::new(p.slot(), p.generation() + 1));
        assert!(matches!(read(&world), ParentUnavailable));
    }
}
