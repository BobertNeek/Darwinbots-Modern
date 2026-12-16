//! Opt-in device-resident experimental world. Never selected by the legacy
//! Engine; the checkpoint is explicitly not a legacy DB3S save.

mod genome;
mod lab_display;
pub(crate) use lab_display::LabFrame;
#[cfg(test)]
mod native_mixed_genomes;
#[cfg(test)]
mod peer_publication_proof;
#[cfg(test)]
mod positive_actuation_proof;
#[cfg(test)]
mod private_vm_proof;
#[cfg(test)]
mod tests;
#[cfg(test)]
mod virtual_packet_proof;

pub use crate::world::resident_starter::{PreparedResidentStarter, ResidentStarterOptions};
use crate::{EngineError, GpuAdapterReceipt, LegacyDna};
use bytemuck::{Pod, Zeroable};
use serde::{Deserialize, Serialize};
use std::sync::{Arc, Mutex};
use wgpu::util::DeviceExt;

const SHADER: &str = include_str!("resident_world/world.wgsl");
pub(crate) const VERSION: u16 = 13;
pub(crate) const NATIVE_PHOTOSYNTHESIS_VERSION: u16 = 14;
pub(crate) const NATIVE_SNAPSHOT_CONTACT_VERSION: u16 = 15;
pub(crate) const NATIVE_BROWNIAN_INERTIA_VERSION: u16 = 16;
pub(crate) const NATIVE_JOINT_PHASES_VERSION: u16 = 17;
const FIXED_NATIVE_PORTS_VERSION: u16 = 21;
const PRIVATE_NATIVE_VM_VERSION: u16 = 22;
const NATIVE_PEER_PORTS_VERSION: u16 = 23;
const NATIVE_ACTUATION_SHOT_VERSION: u16 = 24;
const NATIVE_VIRTUAL_SHOT_VERSION: u16 = 25;
pub(crate) const TURBO_MUTABLE_DNA_VERSION: u16 = 26;
pub(crate) const MUTABLE_DNA_MAX_BLOCKS: usize = 192;
pub(crate) const MUTABLE_DNA_STRIDE: usize = 2 + 2 * MUTABLE_DNA_MAX_BLOCKS;
pub(crate) const EXT_STRIDE: usize = 40;
pub(crate) const SCENT_COUNT: usize = 32;
pub(crate) const SCENT_WORDS: usize = 4;
const MAILBOX_WORDS: usize = 8;
const VIRTUAL_SCRATCH_WORDS: usize = 65;
const TASTE_WORDS: usize = 4;
const ACTUATION_SCRATCH_WORDS: usize = 5;
const PEER_WORDS: usize = 5;
const PRIVATE_VM_WORDS: usize = 64;
const PRIVATE_VM_COMMANDS: usize = 2;
const PROPOSAL_WORDS: usize = 14;
fn zero(value: &u32) -> bool {
    *value == 0
}
fn disabled(value: &bool) -> bool {
    !*value
}
const CONTROL_WORDS: usize = 64;
const MAX_BODY_UNITS: i32 = 1_000_000;
pub(crate) const MAX_CAPACITY: usize = 16_384;
pub(crate) const BATCH_LIMIT: u32 = 1_024;
pub(crate) const FLIGHT_DEPTH: usize = 48;
pub(crate) const MAX_ENV_ITEMS: usize = 16;

fn reject(message: impl Into<String>) -> EngineError {
    EngineError::Invariant(format!("resident-world admission: {}", message.into()))
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
pub enum ResidentGeometry {
    #[default]
    Exhaustive,
    /// Device-built local occupancy. Visits bodies in original slot order.
    CellBitsets,
    /// Sparse contact-size GPU hash. Certifies local sight, otherwise
    /// conservatively reruns the sight query against all bodies.
    FineHash,
}

#[derive(Clone, Copy, Debug, PartialEq, Serialize, Deserialize)]
pub struct ResidentLightCycle {
    pub day_ticks: u32,
    pub dark_ticks: u32,
    /// The illuminated half-open band as fractions of the world's height.
    pub band: [f32; 2],
}

#[derive(Clone, Copy, Debug, PartialEq, Serialize, Deserialize)]
pub struct ResidentNativeScale {
    pub native_units_per_device: f32,
    pub max_contact_diameter: f32,
    pub ambient_impulse: f32,
    pub plant_body_permille: u32,
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
pub enum ResidentSettleSchedule {
    #[default]
    FixedSlots,
    /// Deterministic per-tick device work distribution. Claims remain first
    /// successful GPU atomic reservation, with no per-claim priority or sort.
    PermutedWork,
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
pub enum ResidentFeeding {
    #[default]
    InstantBodyStock,
    /// Stock profile only: owned finite energy travels out and returns through
    /// device projectiles; no CPU transfer or per-claim winner priority.
    NativeEnergyFlight,
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
pub enum ResidentFlightRule {
    #[default]
    StaticLinear,
    RelativeLinear,
    StaticNativePower,
    RelativeNativePower,
    /// Native nominal/distance-decayed outbound dose and 90% donor debit;
    /// the settled return remains the conservative legacy resident rule.
    StaticNativeDose,
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
pub enum ResidentLaunchPhase {
    #[default]
    CurrentCut,
    /// New packet appears after material/movement from post-motion device
    /// state, and cannot participate in collision until the next tick.
    PostMotion,
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
pub enum ResidentChloroplastBudget {
    #[default]
    EnergyConversion,
    /// Pricing in the fresh, stock Starter reference. Chloroplast matter is
    /// accounted separately instead of withdrawing one energy per organelle.
    StarterZeroCost,
}

#[derive(Clone, Copy, Debug, PartialEq, Serialize, Deserialize)]
pub struct ResidentConfig {
    pub extent: [f32; 2],
    pub seed: u32,
    pub sight: f32,
    pub bite_reach: f32,
    pub bite_units: i32,
    pub upkeep: i32,
    pub photosynthesis: i32,
    /// A bound of 1_000_000 means every successful offspring is eligible.
    pub mutation_per_million: u32,
    pub acceleration: f32,
    pub drag: f32,
    pub maximum_speed: f32,
    #[serde(default)]
    pub geometry: ResidentGeometry,
    /// None leaves the original resident projection of constant autotroph gain.
    #[serde(default)]
    pub light_cycle: Option<ResidentLightCycle>,
    #[serde(default)]
    pub native_scale: Option<ResidentNativeScale>,
    #[serde(default)]
    pub settle_schedule: ResidentSettleSchedule,
    #[serde(default)]
    pub feeding: ResidentFeeding,
    #[serde(default)]
    pub flight_rule: ResidentFlightRule,
    #[serde(default)]
    pub chloroplast_budget: ResidentChloroplastBudget,
    #[serde(default)]
    pub launch_phase: ResidentLaunchPhase,
    /// Select the verified native prior-publication state for genuine
    /// age-zero stock animals/plants. Contact, movement and DNA still run.
    #[serde(default)]
    pub native_cold_senses: bool,
    /// Match the verified fixed-daylight stock's late plant material pass.
    #[serde(default, skip_serializing_if = "disabled")]
    pub native_photosynthesis: bool,
    /// Stock dry profile only: side-by-side material-aware Jacobi contacts.
    #[serde(default, skip_serializing_if = "disabled")]
    pub native_snapshot_contacts: bool,
    /// Match the verified dry stock plant's mass-scaled ambient motion.
    #[serde(default, skip_serializing_if = "disabled")]
    pub native_brownian_inertia: bool,
    /// Separate research VM profile with demanded fixed native eye ports and
    /// signed directional actuators. Not an ordinary save or Lab selector.
    #[serde(default, skip_serializing_if = "disabled")]
    pub native_fixed_ports: bool,
    /// Separate bounded same-actor native register/command VM.
    #[serde(default, skip_serializing_if = "disabled")]
    pub native_private_vm: bool,
    /// Isolated experimental native contact and peer I/O phase.
    #[serde(default, skip_serializing_if = "disabled")]
    pub native_peer_ports: bool,
    /// Separate positive .up information flight experiment, not arbitrary writes.
    #[serde(default, skip_serializing_if = "disabled")]
    pub native_actuation_shot: bool,
    /// Fixed formation expense paid only when a real information flight launches.
    #[serde(default, skip_serializing_if = "zero")]
    pub actuation_shot_cost: u32,
    /// Opt-in bounded virtual game words, not an arbitrary native VM.
    #[serde(default, skip_serializing_if = "disabled")]
    pub native_virtual_shots: bool,
    /// GPU Turbo Pond mode: per-organism mutable bytecode arena on GPU.
    #[serde(default, skip_serializing_if = "disabled")]
    pub mutable_dna: bool,
}
impl Default for ResidentConfig {
    fn default() -> Self {
        Self {
            extent: [128., 128.],
            seed: 37,
            sight: 20.,
            bite_reach: 3.5,
            bite_units: 18,
            upkeep: 1,
            photosynthesis: 7,
            mutation_per_million: 20_000,
            acceleration: 0.035,
            drag: 0.89,
            maximum_speed: 2.5,
            geometry: ResidentGeometry::Exhaustive,
            light_cycle: None,
            native_scale: None,
            settle_schedule: ResidentSettleSchedule::FixedSlots,
            feeding: ResidentFeeding::InstantBodyStock,
            flight_rule: ResidentFlightRule::StaticLinear,
            chloroplast_budget: ResidentChloroplastBudget::EnergyConversion,
            launch_phase: ResidentLaunchPhase::CurrentCut,
            native_cold_senses: false,
            native_photosynthesis: false,
            native_snapshot_contacts: false,
            native_brownian_inertia: false,
            native_fixed_ports: false,
            native_private_vm: false,
            native_peer_ports: false,
            native_actuation_shot: false,
            actuation_shot_cost: 0,
            native_virtual_shots: false,
            mutable_dna: false,
        }
    }
}

#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct ResidentGenome {
    pub dna: LegacyDna,
    pub autotroph: bool,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq, Pod, Zeroable, Serialize, Deserialize)]
pub struct ResidentBody {
    pub position: [f32; 2],
    pub velocity: [f32; 2],
    pub energy: i32,
    pub stock: i32,
    pub heading: f32,
    pub allele_delta: i32,
    pub generation: u32,
    pub genome: u32,
    pub alive: u32,
    pub lineage_mutations: u32,
    #[serde(default)]
    pub chloroplasts: i32,
    /// Energy-equivalent tenths of a slime unit.
    #[serde(default)]
    pub slime_tenths: i32,
    #[serde(default)]
    pub waste: i32,
    #[serde(default)]
    pub age: u32,
    /// Physical size in the same normalized units as position.
    #[serde(default)]
    pub radius: f32,
    #[serde(default)]
    /// Reserved zero in older modes; v14 stores two signed light remainders.
    pub radius_pad: u32,
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
pub struct ResidentCounts {
    pub dna_runs: u32,
    pub visible_targets: u32,
    pub valid_claims: u32,
    pub grants: u32,
    pub feed_units: u32,
    pub movements: u32,
    pub births: u32,
    pub deaths: u32,
    pub mutations: u32,
    pub photosynthetic_units: u32,
    pub upkeep_units: u32,
    pub removal_units: u32,
    pub vacant_slot_rejections: u32,
}
impl ResidentCounts {
    fn words(self) -> [u32; 13] {
        [
            self.dna_runs,
            self.visible_targets,
            self.valid_claims,
            self.grants,
            self.feed_units,
            self.movements,
            self.births,
            self.deaths,
            self.mutations,
            self.photosynthetic_units,
            self.upkeep_units,
            self.removal_units,
            self.vacant_slot_rejections,
        ]
    }
    fn from_words(w: &[u32]) -> Self {
        Self {
            dna_runs: w[0],
            visible_targets: w[1],
            valid_claims: w[2],
            grants: w[3],
            feed_units: w[4],
            movements: w[5],
            births: w[6],
            deaths: w[7],
            mutations: w[8],
            photosynthetic_units: w[9],
            upkeep_units: w[10],
            removal_units: w[11],
            vacant_slot_rejections: w[12],
        }
    }
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq, Pod, Zeroable, Serialize, Deserialize)]
pub struct ResidentFlight {
    pub position: [f32; 2],
    pub velocity: [f32; 2],
    /// 1 = outgoing feed; 2 = energy return; v24 only: 3 = typed .up information.
    pub phase: u32,
    pub ticks_left: u32,
    pub owner: u32,
    pub owner_generation: u32,
    /// Phase 3 packs a signed native command, not resource units.
    pub payload: i32,
    /// Phase 3 packs the exact implemented virtual actuator id, currently 1.
    pub nominal_power: i32,
    pub slot: u32,
    pub initial_ticks: u32,
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
pub struct ResidentFlightTotals {
    pub launched: u32,
    pub outbound_expired: u32,
    pub donor_impacts: u32,
    pub payloads_created: u32,
    pub energy_reserved: u32,
    pub returns_arrived: u32,
    pub returns_expired: u32,
}
impl ResidentFlightTotals {
    fn words(self) -> [u32; 7] {
        [
            self.launched,
            self.outbound_expired,
            self.donor_impacts,
            self.payloads_created,
            self.energy_reserved,
            self.returns_arrived,
            self.returns_expired,
        ]
    }
    fn from_words(w: &[u32]) -> Self {
        Self {
            launched: w[0],
            outbound_expired: w[1],
            donor_impacts: w[2],
            payloads_created: w[3],
            energy_reserved: w[4],
            returns_arrived: w[5],
            returns_expired: w[6],
        }
    }
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
pub struct ResidentActuationTotals {
    pub launched: u32,
    pub delivered: u32,
    pub competing: u32,
    pub expired: u32,
    pub expense: u32,
    #[serde(default, skip_serializing_if = "zero")]
    pub protected: u32,
    #[serde(default, skip_serializing_if = "zero")]
    pub flavor_only: u32,
}
impl ResidentActuationTotals {
    fn is_empty(&self) -> bool {
        *self == Self::default()
    }
    fn words(self) -> [u32; 5] {
        [
            self.launched,
            self.delivered,
            self.competing,
            self.expired,
            self.expense,
        ]
    }
    fn from_words(v: &[u32], optional: &[u32]) -> Self {
        Self {
            launched: v[0],
            delivered: v[1],
            competing: v[2],
            expired: v[3],
            expense: v[4],
            protected: optional[0],
            flavor_only: optional[1],
        }
    }
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Pod, Zeroable, Serialize, Deserialize)]
pub struct ResidentPeerState {
    pub out1: i32,
    pub in1: i32,
    /// Bit 0 is hit, bits 1..4 are up/down/right/left.
    pub touch: u32,
    /// Zero is no reference. Otherwise the chosen source slot plus one.
    pub source_slot: u32,
    pub source_generation: u32,
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Serialize, Deserialize)]
pub struct ResidentBiome {
    pub center: [f32; 2],
    pub radius: f32,
    /// 1 = LightZone, 2 = ThermalVent, 3 = FluidCurrent, 4 = ViscosityZone, 5 = ToxinPocket
    pub kind: u32,
    pub param0: f32,
    pub param1: f32,
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Serialize, Deserialize)]
pub struct ResidentTeleporter {
    pub source: [f32; 2],
    pub radius: f32,
    pub destination: [f32; 2],
    pub random_destination: bool,
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
pub struct ResidentCheckpoint {
    /// Resident-world-v13 format; never load these bytes in SaveFile::decode.
    pub version: u16,
    pub tick: u32,
    pub config: ResidentConfig,
    pub genomes: Vec<ResidentGenome>,
    pub bodies: Vec<ResidentBody>,
    #[serde(default)]
    pub flights: Vec<ResidentFlight>,
    #[serde(default)]
    pub flight_totals: ResidentFlightTotals,
    /// Cumulative chloroplast construction attributed to environmental matter.
    /// The source is not credited to usable organism energy or stock.
    #[serde(default)]
    pub environmental_chloroplast_units: u32,
    /// One 64-word segment per slot. Addresses 40..99; words 60..64 reserved.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub private_vm: Vec<i32>,
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub peer_state: Vec<ResidentPeerState>,
    #[serde(default, skip_serializing_if = "ResidentActuationTotals::is_empty")]
    pub actuation_totals: ResidentActuationTotals,
    /// This cut's signed up/down/right/left virtual shot taste; next DNA consumes it.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub shot_taste: Vec<[i32; TASTE_WORDS]>,
    /// Per-slot mutable GPU bytecode arena when `config.mutable_dna` is enabled.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub slot_dna: Vec<i32>,
    /// Optional GPU obstacle AABBs `[min_x, min_y, max_x, max_y]` in device units (up to 16).
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub obstacles: Vec<[f32; 4]>,
    /// Optional GPU circular biome zones in device units (up to 16).
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub biomes: Vec<ResidentBiome>,
    /// Optional GPU local teleporters in device units (up to 16).
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub teleporters: Vec<ResidentTeleporter>,
    /// Per-slot extended GPU state (shell, venom, poison, ties, viruses, flagella, cell powers).
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub slot_ext: Vec<i32>,
    /// Drifting GPU chemical scent puffs (`SCENT_COUNT * SCENT_WORDS` words).
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub scents: Vec<i32>,
    pub counts: ResidentCounts,
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq, Serialize)]
pub struct ResidentIo {
    pub submitted_tick_requests: u64,
    pub simulation_submissions: u64,
    pub checkpoint_submissions: u64,
    pub maps: u64,
    pub frame_reads: u64,
    pub downloaded_bytes: u64,
    pub setup_upload_bytes: u64,
    pub waits: u64,
}

/// Separate read-only projection, not a legacy Snapshot or edit/save authority.
#[derive(Debug, Serialize)]
pub struct ResidentFrame {
    pub tick: u32,
    pub fault: u32,
    pub world_size: [f32; 2],
    pub capacity: u32,
    pub births: u32,
    pub deaths: u32,
    pub mutations: u32,
    pub mutable_dna: bool,
    pub lighting_active_at_next_tick: Option<bool>,
    pub cells: Vec<ResidentFrameCell>,
}

#[derive(Clone, Copy, Debug, PartialEq, Serialize)]
pub struct ResidentFrameCell {
    pub slot: u32,
    pub generation: u32,
    pub genome: u32,
    pub position: [f32; 2],
    pub radius: f32,
    pub native_heading: f32,
    pub energy: i32,
    pub chloroplasts: i32,
    pub soil_or_body_stock: i32,
    pub lineage_mutations: u32,
    pub age: u32,
    pub velocity: [f32; 2],
    pub waste: i32,
    pub slime_tenths: i32,
}

#[derive(Debug)]
pub struct ResidentRead {
    /// Nonzero means the offending tick was not committed. The last complete
    /// world remains inspectable/reopenable; there is no CPU fallback.
    pub fault: u32,
    pub checkpoint: ResidentCheckpoint,
    /// Physical work in the last completed tick; not saved simulation state.
    pub spatial: ResidentSpatialStats,
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct ResidentSpatialStats {
    pub grid_insertions: u32,
    pub candidate_visits: u32,
    pub certified_local_vision: u32,
}

#[repr(C)]
#[derive(Clone, Copy, Pod, Zeroable)]
struct Params {
    size: [f32; 2],
    capacity: u32,
    program_count: u32,
    sight: f32,
    bite_reach: f32,
    acceleration: f32,
    drag: f32,
    maximum_speed: f32,
    seed: u32,
    bite_units: i32,
    upkeep: i32,
    photosynthesis: i32,
    mutation_per_million: u32,
    cell_dimensions: [u32; 2],
    geometry: u32,
    words_per_cell: u32,
    bitset_words: u32,
    native_photosynthesis: u32,
    sun_band: [f32; 2],
    day_ticks: u32,
    dark_ticks: u32,
    fine_dimensions: [u32; 2],
    fine_buckets: u32,
    native_phase_options: u32,
    native_units_per_device: f32,
    max_contact_diameter: f32,
    ambient_impulse: f32,
    plant_body_permille: u32,
    schedule: [u32; 4],
    transport: [u32; 4],
    env_counts: [u32; 4],
    obstacles: [[f32; 4]; MAX_ENV_ITEMS],
    biomes_geo: [[f32; 4]; MAX_ENV_ITEMS],
    biomes_param: [[f32; 4]; MAX_ENV_ITEMS],
    teleporters_src: [[f32; 4]; MAX_ENV_ITEMS],
    teleporters_dst: [[f32; 4]; MAX_ENV_ITEMS],
}

// Live edits upload new state, but the shader and its layout are unchanged.
// Keep the device and compiled pipelines together for this pond only.
struct ResidentProgram {
    device: wgpu::Device,
    queue: wgpu::Queue,
    adapter: GpuAdapterReceipt,
    layout: wgpu::BindGroupLayout,
    stages: Vec<wgpu::ComputePipeline>,
    uncaptured_error: Arc<Mutex<Option<String>>>,
}

impl ResidentProgram {
    async fn new(native_peer_ports: bool) -> Result<Self, EngineError> {
        let instance = crate::physics::compute_instance();
        let adapter = instance
            .request_adapter(&wgpu::RequestAdapterOptions {
                power_preference: wgpu::PowerPreference::HighPerformance,
                compatible_surface: None,
                force_fallback_adapter: false,
            })
            .await
            .map_err(|e| EngineError::GpuUnavailable(e.to_string()))?;
        let info = adapter.get_info();
        let receipt = GpuAdapterReceipt {
            name: info.name,
            backend: format!("{:?}", info.backend),
            device_type: format!("{:?}", info.device_type),
        };
        let (device, queue) = adapter
            .request_device(&wgpu::DeviceDescriptor {
                label: Some("Darwinbots resident world (opt-in)"),
                ..wgpu::DeviceDescriptor::default()
            })
            .await
            .map_err(|e| EngineError::GpuUnavailable(e.to_string()))?;
        let uncaptured_error: Arc<Mutex<Option<String>>> = Arc::new(Mutex::new(None));
        {
            let sink = Arc::clone(&uncaptured_error);
            device.on_uncaptured_error(Arc::new(move |err| {
                if let Ok(mut guard) = sink.lock() {
                    if guard.is_none() {
                        *guard = Some(err.to_string());
                    }
                }
            }));
        }
        {
            let sink = Arc::clone(&uncaptured_error);
            device.set_device_lost_callback(move |reason, message| {
                if let Ok(mut guard) = sink.lock() {
                    guard.get_or_insert_with(|| format!("resident device lost ({reason:?}): {message}"));
                }
            });
        }
        let validation = device.push_error_scope(wgpu::ErrorFilter::Validation);
        let layout = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("resident world stages"),
            entries: &[
                entry(0, false),
                entry(1, false),
                entry(2, false),
                entry(3, false),
                entry(4, false),
                entry(5, false),
                wgpu::BindGroupLayoutEntry {
                    binding: 6,
                    visibility: wgpu::ShaderStages::COMPUTE,
                    ty: wgpu::BindingType::Buffer {
                        ty: wgpu::BufferBindingType::Uniform,
                        has_dynamic_offset: false,
                        min_binding_size: None,
                    },
                    count: None,
                },
                entry(7, false),
                entry(8, false),
            ],
        });
        let pipeline_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("resident protocol"),
            bind_group_layouts: &[Some(&layout)],
            immediate_size: 0,
        });
        let shader = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("device resident Darwinbots"),
            source: wgpu::ShaderSource::Wgsl(SHADER.into()),
        });
        let mut stage_names = vec![
            "begin_tick",
            "mark_cells",
            "sense_compute",
            "settle",
            "energy_flights",
            "apply_totals",
            "spawn_late_shots",
            "births",
            "measure_plant_cover",
            "apply_native_light",
            "commit_tick",
        ];
        if native_peer_ports {
            stage_names.extend(["clear_peer_index", "mark_peer_index", "publish_peer_ports"]);
        }
        let stages = stage_names
            .into_iter()
            .map(|name| {
                device.create_compute_pipeline(&wgpu::ComputePipelineDescriptor {
                    label: Some(name),
                    layout: Some(&pipeline_layout),
                    module: &shader,
                    entry_point: Some(name),
                    compilation_options: Default::default(),
                    cache: None,
                })
            })
            .collect();
        if let Some(e) = validation.pop().await {
            return Err(EngineError::Gpu(e.to_string()));
        }
        Ok(Self {
            device,
            queue,
            adapter: receipt,
            layout,
            stages,
            uncaptured_error,
        })
    }
}

pub struct ResidentWorld {
    program: Arc<ResidentProgram>,
    bodies: wgpu::Buffer,
    control: wgpu::Buffer,
    dna: wgpu::Buffer,
    scents_byte_offset: u64,
    slot_ext_byte_offset: u64,
    slot_dna_byte_offset: u64,
    transport: wgpu::Buffer,
    flight_capacity: usize,
    bindings: wgpu::BindGroup,
    config: ResidentConfig,
    genomes: Vec<ResidentGenome>,
    obstacles: Vec<[f32; 4]>,
    biomes: Vec<ResidentBiome>,
    teleporters: Vec<ResidentTeleporter>,
    capacity: usize,
    spatial_clear_words: u32,
    peer_index_ready: bool,
    io: ResidentIo,
    lab_projection: Option<lab_display::Projection>,
}

impl ResidentWorld {
    pub fn new(
        config: ResidentConfig,
        genomes: Vec<ResidentGenome>,
        bodies: Vec<ResidentBody>,
    ) -> Result<Self, EngineError> {
        let private_vm = if config.native_private_vm {
            vec![0; bodies.len() * PRIVATE_VM_WORDS]
        } else {
            Vec::new()
        };
        let peer_state = if config.native_peer_ports {
            vec![ResidentPeerState::default(); bodies.len()]
        } else {
            Vec::new()
        };
        let shot_taste = if config.native_virtual_shots {
            vec![[0; TASTE_WORDS]; bodies.len()]
        } else {
            Vec::new()
        };
        let slot_dna = if config.mutable_dna {
            let encoded = encode_programs(&config, &genomes)?;
            seed_slot_dna(&bodies, &encoded)
        } else {
            Vec::new()
        };
        Self::restore(ResidentCheckpoint {
            version: resident_version(&config),
            tick: 0,
            config,
            genomes,
            bodies,
            flights: Vec::new(),
            flight_totals: ResidentFlightTotals::default(),
            environmental_chloroplast_units: 0,
            private_vm,
            peer_state,
            actuation_totals: ResidentActuationTotals::default(),
            shot_taste,
            slot_dna,
            obstacles: Vec::new(),
            biomes: Vec::new(),
            teleporters: Vec::new(),
            slot_ext: Vec::new(),
            scents: Vec::new(),
            counts: ResidentCounts::default(),
        })
    }
    pub fn restore(checkpoint: ResidentCheckpoint) -> Result<Self, EngineError> {
        Self::restore_with_previous(checkpoint, None)
    }

    pub(crate) fn restore_with_previous(
        checkpoint: ResidentCheckpoint,
        previous: Option<&Self>,
    ) -> Result<Self, EngineError> {
        validate(&checkpoint)?;
        let encoded = encode_programs(&checkpoint.config, &checkpoint.genomes)?;
        if checkpoint.config.native_private_vm
            && !checkpoint.config.native_virtual_shots
            && checkpoint
                .private_vm
                .chunks_exact(PRIVATE_VM_WORDS)
                .zip(&checkpoint.bodies)
                .any(|(memory, actor)| {
                    (encoded[actor.genome as usize * 6 + 4] & 256) == 0
                        && memory.iter().any(|&value| value != 0)
                })
        {
            return Err(reject(
                "checkpoint supplies private entries for a genome with no private register capability",
            ));
        }
        if checkpoint.config.native_peer_ports {
            for (port, actor) in checkpoint.peer_state.iter().zip(&checkpoint.bodies) {
                let cap = encoded[actor.genome as usize * 6 + 4];
                if (cap & genome::PEER_WRITE == 0 && port.out1 != 0)
                    || (cap & genome::PEER_READ == 0 && port.source_slot != 0)
                    || (cap & genome::TOUCH_READ == 0 && port.touch != 0)
                {
                    return Err(reject("checkpoint supplies nonowned resident peer ports"));
                }
            }
        }
        pollster::block_on(Self::device_world(checkpoint, encoded, previous))
    }

    async fn device_world(
        checkpoint: ResidentCheckpoint,
        programs: Vec<i32>,
        previous: Option<&Self>,
    ) -> Result<Self, EngineError> {
        let ResidentCheckpoint {
            config,
            genomes,
            bodies,
            tick,
            counts,
            flights,
            flight_totals,
            environmental_chloroplast_units,
            private_vm,
            peer_state,
            actuation_totals,
            shot_taste,
            slot_dna: saved_slot_dna,
            obstacles: saved_obstacles,
            biomes: saved_biomes,
            teleporters: saved_teleporters,
            slot_ext: saved_slot_ext,
            scents: saved_scents,
            ..
        } = checkpoint;
        let capacity = bodies.len();
        // Peer ports add three pipeline stages. Never reuse a different stage set.
        // Bindings and all writable buffers stay private until the edit commits.
        let program = match previous.filter(|w| w.config.native_peer_ports == config.native_peer_ports) {
            Some(world) => {
                world.check_gpu_error()?;
                Arc::clone(&world.program)
            }
            None => Arc::new(ResidentProgram::new(config.native_peer_ports).await?),
        };
        let device = &program.device;
        let validation = device.push_error_scope(wgpu::ErrorFilter::Validation);
        let both: Vec<_> = bodies.iter().chain(&bodies).copied().collect();
        let bodies = init(
            device,
            "committed and candidate body banks",
            bytemuck::cast_slice(&both),
            wgpu::BufferUsages::STORAGE | wgpu::BufferUsages::COPY_SRC,
        );
        let mut words = [0u32; CONTROL_WORDS];
        words[1] = tick;
        words[3..16].copy_from_slice(&counts.words());
        words[19..26].copy_from_slice(&flight_totals.words());
        words[27..32].copy_from_slice(&actuation_totals.words());
        words[62] = actuation_totals.protected;
        words[63] = actuation_totals.flavor_only;
        words[26] = environmental_chloroplast_units;
        let control = init(
            device,
            "resident clock and receipts",
            bytemuck::cast_slice(&words),
            wgpu::BufferUsages::STORAGE | wgpu::BufferUsages::COPY_SRC,
        );
        let mut dna_words = programs;
        let scents_byte_offset = (dna_words.len() * size_of::<i32>()) as u64;
        let mut slot_ext_byte_offset = scents_byte_offset;
        let mut slot_dna_byte_offset = scents_byte_offset;
        if config.mutable_dna {
            let mut scent_bank = vec![0i32; SCENT_COUNT * SCENT_WORDS];
            let copy_scents = saved_scents.len().min(scent_bank.len());
            scent_bank[..copy_scents].copy_from_slice(&saved_scents[..copy_scents]);
            dna_words.extend_from_slice(&scent_bank);
            dna_words.extend_from_slice(&scent_bank);

            slot_ext_byte_offset = (dna_words.len() * size_of::<i32>()) as u64;
            let mut ext_bank = vec![0i32; capacity * EXT_STRIDE];
            if saved_slot_ext.len() == ext_bank.len() {
                ext_bank.copy_from_slice(&saved_slot_ext);
            } else {
                for row in ext_bank.chunks_exact_mut(EXT_STRIDE) {
                    row[5] = -1;  // tie_partner = none
                    row[26] = -1; // disguise_genome = none
                }
            }
            dna_words.extend_from_slice(&ext_bank);
            dna_words.extend_from_slice(&ext_bank);

            slot_dna_byte_offset = (dna_words.len() * size_of::<i32>()) as u64;
            dna_words.extend_from_slice(&saved_slot_dna);
            dna_words.extend_from_slice(&saved_slot_dna);
        }
        let program_bytes = bytemuck::cast_slice(&dna_words);
        let dna = init(
            device,
            "validated legacy bytecode and mutable slot dna",
            program_bytes,
            wgpu::BufferUsages::STORAGE | wgpu::BufferUsages::COPY_SRC,
        );
        let proposals = scratch(
            device,
            "resident actor proposals",
            (capacity * PROPOSAL_WORDS * 4) as u64,
        );
        let stock = scratch(device, "finite atomic donor stock", capacity as u64 * 4);
        let vacancies = scratch(device, "birth reservation slots", capacity as u64 * 4);
        let words_per_cell = (capacity as u32).div_ceil(32);
        // Leave a small margin around inclusive cell edges, including float
        // rounding across the wrap seam. Both sight and contact must be present.
        let max_influence = config.native_scale.map_or(config.sight.max(0.9), |s| {
            config.sight + s.max_contact_diameter
        }) * 1.0001;
        let cell_dimensions = config
            .extent
            .map(|axis| ((axis / max_influence).floor() as u32).clamp(1, 32));
        let bitset_words = if config.geometry == ResidentGeometry::CellBitsets {
            cell_dimensions[0] * cell_dimensions[1] * words_per_cell
        } else {
            0
        };
        let cells = scratch(
            device,
            "device-only spatial cell bitsets",
            u64::from(bitset_words.max(1)) * 4,
        );
        let fine_dimensions = config
            .extent
            .map(|axis| ((axis / (0.9 * 1.001)).floor() as u32).clamp(1, 512));
        let fine_buckets = if config.geometry == ResidentGeometry::FineHash {
            (4 * capacity as u32).next_power_of_two()
        } else {
            0
        };
        let flight_capacity = if config.feeding == ResidentFeeding::NativeEnergyFlight {
            capacity * FLIGHT_DEPTH
        } else {
            0
        };
        let (fine, flight_upload_bytes) = if flight_capacity != 0 {
            let row_words = size_of::<ResidentFlight>() / 4;
            let arena = 2 * flight_capacity * row_words + 2 * capacity;
            let added = if config.native_private_vm {
                (2 * PRIVATE_VM_WORDS + PRIVATE_VM_COMMANDS) * capacity
            } else {
                0
            };
            let peer_bank = capacity * PEER_WORDS;
            let peer_base = arena + added;
            let peer_added = if config.native_peer_ports {
                2 * peer_bank
            } else {
                0
            };
            let actuation_words = if config.native_actuation_shot {
                capacity * ACTUATION_SCRATCH_WORDS
            } else {
                0
            };
            let taste_base = peer_base + peer_added + actuation_words;
            let taste_bank = capacity * TASTE_WORDS;
            let virtual_words = if config.native_virtual_shots {
                2 * taste_bank + capacity * VIRTUAL_SCRATCH_WORDS + 2
            } else {
                0
            };
            let turbo_mailbox_words = if config.mutable_dna {
                capacity * MAILBOX_WORDS + 1
            } else {
                0
            };
            let mut words = vec![0_u32; taste_base + virtual_words + turbo_mailbox_words];
            if config.native_virtual_shots {
                let tastes: &[u32] = bytemuck::cast_slice(&shot_taste);
                words[taste_base..taste_base + taste_bank].copy_from_slice(tastes);
                words[taste_base + taste_bank..taste_base + 2 * taste_bank].copy_from_slice(tastes);
            }
            if config.native_peer_ports {
                let state: &[u32] = bytemuck::cast_slice(&peer_state);
                words[peer_base..peer_base + peer_bank].copy_from_slice(state);
                words[peer_base + peer_bank..peer_base + 2 * peer_bank].copy_from_slice(state);
            }
            if config.native_private_vm {
                let bank = capacity * PRIVATE_VM_WORDS;
                let state: &[u32] = bytemuck::cast_slice(&private_vm);
                words[arena..arena + bank].copy_from_slice(state);
                words[arena + bank..arena + 2 * bank].copy_from_slice(state);
            }
            for packet in &flights {
                let start = packet.slot as usize * row_words;
                let packed = bytemuck::cast_slice(std::slice::from_ref(packet));
                let other = start + flight_capacity * row_words;
                words[start..start + row_words].copy_from_slice(packed);
                words[other..other + row_words].copy_from_slice(packed);
            }
            let bytes = bytemuck::cast_slice(&words);
            (
                init(
                    device,
                    "two committed transport banks and material ledger",
                    bytes,
                    wgpu::BufferUsages::STORAGE | wgpu::BufferUsages::COPY_SRC,
                ),
                bytes.len(),
            )
        } else {
            (
                scratch(
                    device,
                    "device-only contact hash key/head/next",
                    u64::from(if fine_buckets == 0 {
                        1
                    } else {
                        2 * fine_buckets + capacity as u32
                    }) * 4,
                ),
                0,
            )
        };
        let sun = config.light_cycle.unwrap_or(ResidentLightCycle {
            day_ticks: 0,
            dark_ticks: 0,
            band: [0., 1.],
        });
        let native = config.native_scale.unwrap_or(ResidentNativeScale {
            native_units_per_device: 0.0,
            max_contact_diameter: 0.9,
            ambient_impulse: 0.0,
            plant_body_permille: 0,
        });
        let mut gpu_obstacles = [[0.0_f32; 4]; MAX_ENV_ITEMS];
        let obstacle_count = saved_obstacles.len().min(MAX_ENV_ITEMS);
        for (dst, &src) in gpu_obstacles.iter_mut().zip(saved_obstacles.iter().take(MAX_ENV_ITEMS)) {
            *dst = src;
        }
        let mut gpu_biomes_geo = [[0.0_f32; 4]; MAX_ENV_ITEMS];
        let mut gpu_biomes_param = [[0.0_f32; 4]; MAX_ENV_ITEMS];
        let biome_count = saved_biomes.len().min(MAX_ENV_ITEMS);
        for (i, b) in saved_biomes.iter().take(MAX_ENV_ITEMS).enumerate() {
            gpu_biomes_geo[i] = [b.center[0], b.center[1], b.radius, b.kind as f32];
            gpu_biomes_param[i] = [b.param0, b.param1, 0.0, 0.0];
        }
        let mut gpu_tp_src = [[0.0_f32; 4]; MAX_ENV_ITEMS];
        let mut gpu_tp_dst = [[0.0_f32; 4]; MAX_ENV_ITEMS];
        let tp_count = saved_teleporters.len().min(MAX_ENV_ITEMS);
        for (i, tp) in saved_teleporters.iter().take(MAX_ENV_ITEMS).enumerate() {
            gpu_tp_src[i] = [
                tp.source[0],
                tp.source[1],
                tp.radius,
                if tp.random_destination { 1.0 } else { 0.0 },
            ];
            gpu_tp_dst[i] = [tp.destination[0], tp.destination[1], 0.0, 0.0];
        }
        let params = Params {
            size: config.extent,
            capacity: capacity as u32,
            program_count: genomes.len() as u32,
            sight: config.sight,
            bite_reach: config.bite_reach,
            acceleration: config.acceleration,
            drag: config.drag,
            maximum_speed: config.maximum_speed,
            seed: config.seed,
            bite_units: config.bite_units,
            upkeep: config.upkeep,
            photosynthesis: config.photosynthesis,
            mutation_per_million: config.mutation_per_million,
            cell_dimensions,
            geometry: match config.geometry {
                ResidentGeometry::Exhaustive => 0,
                ResidentGeometry::CellBitsets => 1,
                ResidentGeometry::FineHash => 2,
            },
            words_per_cell,
            bitset_words,
            native_photosynthesis: u32::from(config.native_photosynthesis),
            sun_band: sun.band,
            day_ticks: sun.day_ticks,
            dark_ticks: sun.dark_ticks,
            fine_dimensions,
            fine_buckets,
            native_phase_options: u32::from(config.native_snapshot_contacts)
                | (u32::from(config.native_brownian_inertia) << 1)
                | (u32::from(config.native_fixed_ports) << 3)
                | (u32::from(config.native_private_vm) << 4)
                | (u32::from(config.native_peer_ports) << 5)
                | (u32::from(config.native_actuation_shot) << 6)
                | (u32::from(config.native_virtual_shots) << 7)
                | (u32::from(config.mutable_dna) << 8),
            native_units_per_device: native.native_units_per_device,
            max_contact_diameter: native.max_contact_diameter,
            ambient_impulse: native.ambient_impulse,
            plant_body_permille: native.plant_body_permille,
            schedule: [
                u32::from(config.settle_schedule == ResidentSettleSchedule::PermutedWork),
                capacity.next_power_of_two() as u32 - 1,
                u32::from(config.chloroplast_budget == ResidentChloroplastBudget::StarterZeroCost),
                u32::from(config.native_cold_senses),
            ],
            transport: if flight_capacity == 0 {
                [0; 4]
            } else {
                [
                    1,
                    FLIGHT_DEPTH as u32,
                    flight_capacity as u32,
                    match config.flight_rule {
                        ResidentFlightRule::StaticLinear => 0,
                        ResidentFlightRule::RelativeLinear => 1,
                        ResidentFlightRule::StaticNativePower => 2,
                        ResidentFlightRule::RelativeNativePower => 3,
                        ResidentFlightRule::StaticNativeDose => 4,
                    } | (u32::from(config.launch_phase == ResidentLaunchPhase::PostMotion) << 3)
                        | (config.actuation_shot_cost << 8),
                ]
            },
            env_counts: [obstacle_count as u32, biome_count as u32, tp_count as u32, 0],
            obstacles: gpu_obstacles,
            biomes_geo: gpu_biomes_geo,
            biomes_param: gpu_biomes_param,
            teleporters_src: gpu_tp_src,
            teleporters_dst: gpu_tp_dst,
        };
        let p = init(
            device,
            "resident mode parameters",
            bytemuck::bytes_of(&params),
            wgpu::BufferUsages::UNIFORM,
        );
        let bindings = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("resident device state"),
            layout: &program.layout,
            entries: &[
                binding(0, &bodies),
                binding(1, &control),
                binding(2, &dna),
                binding(3, &proposals),
                binding(4, &stock),
                binding(5, &vacancies),
                binding(6, &p),
                binding(7, &cells),
                binding(8, &fine),
            ],
        });
        if let Some(e) = validation.pop().await {
            return Err(EngineError::Gpu(e.to_string()));
        }
        let setup_upload_bytes = (both.len() * size_of::<ResidentBody>()
            + CONTROL_WORDS * 4
            + program_bytes.len()
            + flight_upload_bytes
            + size_of::<Params>()) as u64;
        Ok(Self {
            program,
            bodies,
            control,
            dna,
            scents_byte_offset,
            slot_ext_byte_offset,
            slot_dna_byte_offset,
            transport: fine,
            flight_capacity,
            bindings,
            lab_projection: None,
            config,
            genomes,
            obstacles: saved_obstacles,
            biomes: saved_biomes,
            teleporters: saved_teleporters,
            capacity,
            peer_index_ready: false,
            spatial_clear_words: bitset_words
                .max(2 * fine_buckets)
                .max(if flight_capacity == 0 {
                    0
                } else {
                    capacity as u32
                }),
            io: ResidentIo {
                setup_upload_bytes,
                ..Default::default()
            },
        })
    }

    fn check_gpu_error(&self) -> Result<(), EngineError> {
        if let Ok(guard) = self.program.uncaptured_error.lock()
            && let Some(message) = guard.as_ref()
        {
            return Err(EngineError::Gpu(message.clone()));
        }
        Ok(())
    }

    pub fn adapter(&self) -> &GpuAdapterReceipt {
        &self.program.adapter
    }
    pub fn io(&self) -> ResidentIo {
        self.io
    }
    /// Enqueue a multi-tick batch, with no map, wait, or host decision.
    pub fn submit_ticks(&mut self, ticks: u32) -> Result<(), EngineError> {
        self.check_gpu_error()?;
        if ticks == 0 || ticks > BATCH_LIMIT {
            return Err(reject(format!("batch must contain 1..={BATCH_LIMIT} ticks")));
        }
        let mut enc = self
            .program
            .device
            .create_command_encoder(&wgpu::CommandEncoderDescriptor {
                label: Some("resident tick batch"),
            });
        let peer = self.config.native_peer_ports;
        let bitset = self.config.geometry == ResidentGeometry::CellBitsets;
        let actor_groups = (self.capacity as u32).div_ceil(64);
        let dispatch = |enc: &mut wgpu::CommandEncoder, index: usize, groups: u32| {
            let mut pass = enc.begin_compute_pass(&wgpu::ComputePassDescriptor {
                label: Some("resident stage barrier"),
                timestamp_writes: None,
            });
            pass.set_bind_group(0, &self.bindings, &[]);
            pass.set_pipeline(&self.program.stages[index]);
            pass.dispatch_workgroups(groups, 1, 1);
        };
        let clear_groups = self.spatial_clear_words.div_ceil(64).max(1);
        if peer && bitset && !self.peer_index_ready {
            dispatch(&mut enc, 11, clear_groups);
            dispatch(&mut enc, 1, actor_groups);
        }
        for _ in 0..ticks {
            for index in 0..10 {
                if (index == 1 && (peer || self.config.geometry == ResidentGeometry::Exhaustive))
                    || (index == 3 && self.flight_capacity != 0)
                    || (index == 4 && self.flight_capacity == 0)
                    || (index == 6 && self.config.launch_phase != ResidentLaunchPhase::PostMotion)
                    || (matches!(index, 8 | 9) && !self.config.native_photosynthesis)
                {
                    continue;
                }
                let groups = match index {
                    0 if !peer => clear_groups,
                    4 => (self.flight_capacity as u32).div_ceil(64),
                    _ => actor_groups,
                };
                dispatch(&mut enc, index, groups);
            }
            if peer {
                if bitset {
                    // Index the next body bank after lifecycle. No stage
                    // mutates positions between publication and next use.
                    dispatch(&mut enc, 11, clear_groups);
                    dispatch(&mut enc, 12, actor_groups);
                }
                dispatch(&mut enc, 13, actor_groups);
            }
            dispatch(&mut enc, 10, 1);
        }
        self.peer_index_ready |= peer && bitset;
        self.program.queue.submit([enc.finish()]);
        self.io.simulation_submissions += 1;
        self.io.submitted_tick_requests += u64::from(ticks);
        Ok(())
    }
    /// Explicit caller boundary. Never called internally per tick.
    pub fn synchronize(&mut self) -> Result<(), EngineError> {
        self.io.waits += 1;
        self.program.device
            .poll(wgpu::PollType::wait_indefinitely())
            .map_err(|e| EngineError::Gpu(e.to_string()))?;
        self.check_gpu_error()?;
        Ok(())
    }
    /// Map both banks and select only the committed bank. This costs one
    /// separately accounted submission/map/wait, never part of submit_ticks.
    pub fn checkpoint(&mut self) -> Result<ResidentRead, EngineError> {
        self.check_gpu_error()?;
        let (
            words,
            bodies,
            flights,
            private_vm,
            peer_state,
            shot_taste,
            mut slot_dna,
            slot_ext,
            scents,
            _,
        ) = self.read_committed_bank_with_overlay(true, None)?;
        if self.config.mutable_dna {
            for (i, body) in bodies.iter().enumerate() {
                if body.alive == 0 {
                    let start = i * MUTABLE_DNA_STRIDE;
                    slot_dna[start..start + MUTABLE_DNA_STRIDE].fill(0);
                }
            }
        }
        self.io.checkpoint_submissions += 1;
        let read = ResidentRead {
            fault: words[2],
            spatial: ResidentSpatialStats {
                grid_insertions: words[16],
                candidate_visits: words[17],
                certified_local_vision: words[18],
            },
            checkpoint: ResidentCheckpoint {
                version: resident_version(&self.config),
                tick: words[1],
                config: self.config,
                genomes: self.genomes.clone(),
                bodies,
                flights,
                flight_totals: ResidentFlightTotals::from_words(&words[19..26]),
                environmental_chloroplast_units: words[26],
                private_vm,
                peer_state,
                actuation_totals: ResidentActuationTotals::from_words(
                    &words[27..32],
                    &words[62..64],
                ),
                shot_taste,
                slot_dna,
                obstacles: self.obstacles.clone(),
                biomes: self.biomes.clone(),
                teleporters: self.teleporters.clone(),
                slot_ext,
                scents,
                counts: ResidentCounts::from_words(&words[3..16]),
            },
        };
        validate(&read.checkpoint)?;
        Ok(read)
    }

    /// Read a single slot's current DNA text from GPU (for UI cell inspection).
    pub fn read_slot_dna(&mut self, slot: u32) -> Result<String, EngineError> {
        self.check_gpu_error()?;
        let index = slot as usize;
        if index >= self.capacity {
            return Err(reject("slot out of range"));
        }
        let (words, bodies, _, _, _, _, _, _, _, _) =
            self.read_committed_bank_with_overlay(false, None)?;
        let body = bodies[index];
        if body.alive == 0 {
            return Err(reject("slot is not occupied by a living organism"));
        }
        if !self.config.mutable_dna {
            return Ok(self.genomes[body.genome as usize].dna.to_source());
        }
        let bank = words[0] as usize;
        let row_bytes = (MUTABLE_DNA_STRIDE * size_of::<i32>()) as u64;
        let offset = self.slot_dna_byte_offset
            + ((bank * self.capacity + index) * MUTABLE_DNA_STRIDE * size_of::<i32>()) as u64;
        let staging = self.program.device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("single slot GPU DNA inspection"),
            size: row_bytes,
            usage: wgpu::BufferUsages::COPY_DST | wgpu::BufferUsages::MAP_READ,
            mapped_at_creation: false,
        });
        let mut enc = self
            .program
            .device
            .create_command_encoder(&wgpu::CommandEncoderDescriptor::default());
        enc.copy_buffer_to_buffer(&self.dna, offset, &staging, 0, row_bytes);
        self.program.queue.submit([enc.finish()]);
        self.io.maps += 1;
        let slice = staging.slice(..);
        let (send, recv) = std::sync::mpsc::sync_channel(1);
        slice.map_async(wgpu::MapMode::Read, move |result| {
            let _ = send.send(result);
        });
        self.synchronize()?;
        recv.recv()
            .map_err(|e| EngineError::Gpu(e.to_string()))?
            .map_err(|e| EngineError::Gpu(e.to_string()))?;
        let mapped = slice.get_mapped_range();
        let row: &[i32] = bytemuck::cast_slice(&mapped);
        let text = genome::format_bytecode(row);
        drop(mapped);
        staging.unmap();
        self.io.downloaded_bytes += row_bytes;
        Ok(text)
    }

    /// Explicit display boundary, never called by the simulation itself.
    pub fn frame(&mut self) -> Result<ResidentFrame, EngineError> {
        self.check_gpu_error()?;
        let (words, bodies, _, _, _, _, _, _, _, _) =
            self.read_committed_bank_with_overlay(false, None)?;
        self.io.frame_reads += 1;
        Ok(self.project_frame(words, bodies))
    }

    /// Renderer-only physical projection. No step or checkpoint serialization.
    pub(crate) fn lab_frame(&mut self) -> Result<LabFrame, EngineError> {
        self.check_gpu_error()?;
        let projection = match self.lab_projection.take() {
            Some(existing) => existing,
            None => lab_display::Projection::new(self)?,
        };
        let read = self.read_committed_bank_with_overlay(false, Some(&projection));
        self.lab_projection = Some(projection);
        let (words, bodies, _, _, _, _, _, slot_ext, scents, overlay) = read?;
        let scale = self
            .config
            .native_scale
            .map_or(1., |n| n.native_units_per_device);
        let (live_packets, packets) = lab_display::decode(&overlay, scale, self.flight_capacity)?;
        self.io.frame_reads += 1;
        Ok(LabFrame {
            frame: self.project_frame(words, bodies),
            packets,
            live_packets,
            adapter: (&self.program.adapter).into(),
            io: self.io,
            slot_ext,
            scents,
        })
    }

    fn project_frame(
        &self,
        words: [u32; CONTROL_WORDS],
        bodies: Vec<ResidentBody>,
    ) -> ResidentFrame {
        let tick = words[1];
        let counts = ResidentCounts::from_words(&words[3..16]);
        let scale = self
            .config
            .native_scale
            .map_or(1.0, |n| n.native_units_per_device);
        let cells = bodies
            .into_iter()
            .enumerate()
            .filter(|(_, b)| b.alive != 0)
            .map(|(slot, b)| ResidentFrameCell {
                slot: slot as u32,
                generation: b.generation,
                genome: b.genome,
                position: b.position.map(|p| p * scale),
                radius: if self.config.native_scale.is_some() {
                    b.radius * scale
                } else {
                    0.45
                },
                native_heading: (-b.heading).rem_euclid(std::f32::consts::TAU),
                energy: b.energy,
                chloroplasts: b.chloroplasts,
                soil_or_body_stock: b.stock,
                lineage_mutations: b.lineage_mutations,
                age: b.age,
                velocity: b.velocity.map(|v| v * scale),
                waste: b.waste,
                slime_tenths: b.slime_tenths,
            })
            .collect();
        ResidentFrame {
            tick,
            fault: words[2],
            world_size: self.config.extent.map(|w| w * scale),
            capacity: self.capacity as u32,
            births: counts.births,
            deaths: counts.deaths,
            mutations: counts.mutations,
            mutable_dna: self.config.mutable_dna,
            lighting_active_at_next_tick: self
                .config
                .light_cycle
                .map(|l| tick % (l.day_ticks + l.dark_ticks) < l.day_ticks),
            cells,
        }
    }

    #[allow(clippy::type_complexity)]
    fn read_committed_bank_with_overlay(
        &mut self,
        include_flights: bool,
        display: Option<&lab_display::Projection>,
    ) -> Result<
        (
            [u32; CONTROL_WORDS],
            Vec<ResidentBody>,
            Vec<ResidentFlight>,
            Vec<i32>,
            Vec<ResidentPeerState>,
            Vec<[i32; TASTE_WORDS]>,
            Vec<i32>,
            Vec<i32>,
            Vec<i32>,
            Vec<u32>,
        ),
        EngineError,
    > {
        let body_bytes = (self.capacity * 2 * size_of::<ResidentBody>()) as u64;
        let control_bytes = (CONTROL_WORDS * 4) as u64;
        let flight_bytes = if include_flights {
            2 * self.flight_capacity * size_of::<ResidentFlight>()
        } else {
            0
        } as u64;
        let header_end = body_bytes + control_bytes;
        let flight_end = header_end + flight_bytes;
        let private_bytes = if include_flights && self.config.native_private_vm {
            (2 * self.capacity * PRIVATE_VM_WORDS * size_of::<i32>()) as u64
        } else {
            0
        };
        let private_end = flight_end + private_bytes;
        let peer_bytes = if include_flights && self.config.native_peer_ports {
            (2 * self.capacity * size_of::<ResidentPeerState>()) as u64
        } else {
            0
        };
        let peer_end = private_end + peer_bytes;
        let taste_bytes = if include_flights && self.config.native_virtual_shots {
            (2 * self.capacity * TASTE_WORDS * 4) as u64
        } else {
            0
        };
        let transport_end = peer_end + taste_bytes;
        let include_ext = (include_flights || display.is_some()) && self.config.mutable_dna;
        let scent_bytes = if include_ext {
            (2 * SCENT_COUNT * SCENT_WORDS * size_of::<i32>()) as u64
        } else {
            0
        };
        let scent_end = transport_end + scent_bytes;
        let slot_ext_bytes = if include_ext {
            (2 * self.capacity * EXT_STRIDE * size_of::<i32>()) as u64
        } else {
            0
        };
        let slot_ext_end = scent_end + slot_ext_bytes;
        let slot_dna_bytes = if include_flights && self.config.mutable_dna {
            (2 * self.capacity * MUTABLE_DNA_STRIDE * size_of::<i32>()) as u64
        } else {
            0
        };
        let slot_dna_end = slot_ext_end + slot_dna_bytes;
        let bytes = slot_dna_end + display.map_or(0, |_| lab_display::DRAW_BYTES);
        let staging = self.program.device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("explicit resident checkpoint"),
            size: bytes,
            usage: wgpu::BufferUsages::COPY_DST | wgpu::BufferUsages::MAP_READ,
            mapped_at_creation: false,
        });
        let mut enc = self
            .program
            .device
            .create_command_encoder(&wgpu::CommandEncoderDescriptor {
                label: Some("checkpoint resident buffers"),
            });
        enc.copy_buffer_to_buffer(&self.bodies, 0, &staging, 0, body_bytes);
        enc.copy_buffer_to_buffer(&self.control, 0, &staging, body_bytes, control_bytes);
        if flight_bytes != 0 {
            enc.copy_buffer_to_buffer(&self.transport, 0, &staging, header_end, flight_bytes);
        }
        if private_bytes != 0 {
            let arena = flight_bytes + (2 * self.capacity * size_of::<u32>()) as u64;
            enc.copy_buffer_to_buffer(&self.transport, arena, &staging, flight_end, private_bytes);
        }
        if peer_bytes != 0 {
            let arena = flight_bytes
                + (self.capacity * (2 + 2 * PRIVATE_VM_WORDS + PRIVATE_VM_COMMANDS) * 4) as u64;
            enc.copy_buffer_to_buffer(&self.transport, arena, &staging, private_end, peer_bytes);
        }
        if taste_bytes != 0 {
            let arena = flight_bytes
                + (self.capacity
                    * (2 + 2 * PRIVATE_VM_WORDS
                        + PRIVATE_VM_COMMANDS
                        + 2 * PEER_WORDS
                        + ACTUATION_SCRATCH_WORDS)
                    * 4) as u64;
            enc.copy_buffer_to_buffer(&self.transport, arena, &staging, peer_end, taste_bytes);
        }
        if scent_bytes != 0 {
            enc.copy_buffer_to_buffer(
                &self.dna,
                self.scents_byte_offset,
                &staging,
                transport_end,
                scent_bytes,
            );
        }
        if slot_ext_bytes != 0 {
            enc.copy_buffer_to_buffer(
                &self.dna,
                self.slot_ext_byte_offset,
                &staging,
                scent_end,
                slot_ext_bytes,
            );
        }
        if slot_dna_bytes != 0 {
            enc.copy_buffer_to_buffer(
                &self.dna,
                self.slot_dna_byte_offset,
                &staging,
                slot_ext_end,
                slot_dna_bytes,
            );
        }
        if let Some(display) = display {
            display.record(&mut enc);
            enc.copy_buffer_to_buffer(
                &display.data,
                0,
                &staging,
                slot_dna_end,
                lab_display::DRAW_BYTES,
            );
        }
        self.program.queue.submit([enc.finish()]);
        self.io.maps += 1;
        let slice = staging.slice(..);
        let (send, recv) = std::sync::mpsc::sync_channel(1);
        slice.map_async(wgpu::MapMode::Read, move |result| {
            let _ = send.send(result);
        });
        self.synchronize()?;
        recv.recv()
            .map_err(|e| EngineError::Gpu(e.to_string()))?
            .map_err(|e| EngineError::Gpu(e.to_string()))?;
        let mapped = slice.get_mapped_range();
        let words: &[u32] = bytemuck::cast_slice(&mapped[body_bytes as usize..header_end as usize]);
        let all: &[ResidentBody] = bytemuck::cast_slice(&mapped[..body_bytes as usize]);
        let offset = (words[0] as usize)
            .checked_mul(self.capacity)
            .filter(|n| *n <= self.capacity)
            .ok_or_else(|| EngineError::Gpu("invalid resident world bank".into()))?;
        let bodies = all[offset..offset + self.capacity].to_vec();
        let flights = if flight_bytes != 0 {
            let all: &[ResidentFlight] =
                bytemuck::cast_slice(&mapped[header_end as usize..flight_end as usize]);
            let cut = (words[0] as usize) * self.flight_capacity;
            all[cut..cut + self.flight_capacity]
                .iter()
                .filter(|p| p.phase != 0)
                .copied()
                .collect()
        } else {
            Vec::new()
        };
        let words: [u32; CONTROL_WORDS] = words
            .try_into()
            .map_err(|_| EngineError::Gpu("invalid resident control record".into()))?;
        let private_vm = if private_bytes != 0 {
            let w: &[i32] =
                bytemuck::cast_slice(&mapped[flight_end as usize..private_end as usize]);
            let stride = self.capacity * PRIVATE_VM_WORDS;
            let cut = words[0] as usize * stride;
            w[cut..cut + stride].to_vec()
        } else {
            Vec::new()
        };
        let peer_state = if peer_bytes != 0 {
            let p: &[ResidentPeerState] =
                bytemuck::cast_slice(&mapped[private_end as usize..peer_end as usize]);
            p[offset..offset + self.capacity].to_vec()
        } else {
            Vec::new()
        };
        let shot_taste = if taste_bytes != 0 {
            let tastes: &[[i32; TASTE_WORDS]] =
                bytemuck::cast_slice(&mapped[peer_end as usize..transport_end as usize]);
            tastes[offset..offset + self.capacity].to_vec()
        } else {
            Vec::new()
        };
        let scents = if scent_bytes != 0 {
            let all_s: &[i32] =
                bytemuck::cast_slice(&mapped[transport_end as usize..scent_end as usize]);
            let stride = SCENT_COUNT * SCENT_WORDS;
            let cut = words[0] as usize * stride;
            all_s[cut..cut + stride].to_vec()
        } else {
            Vec::new()
        };
        let slot_ext = if slot_ext_bytes != 0 {
            let all_e: &[i32] =
                bytemuck::cast_slice(&mapped[scent_end as usize..slot_ext_end as usize]);
            let stride = self.capacity * EXT_STRIDE;
            let cut = words[0] as usize * stride;
            all_e[cut..cut + stride].to_vec()
        } else {
            Vec::new()
        };
        let slot_dna = if slot_dna_bytes != 0 {
            let all_dna: &[i32] =
                bytemuck::cast_slice(&mapped[slot_ext_end as usize..slot_dna_end as usize]);
            let stride = self.capacity * MUTABLE_DNA_STRIDE;
            let cut = words[0] as usize * stride;
            all_dna[cut..cut + stride].to_vec()
        } else {
            Vec::new()
        };
        let overlay = if display.is_some() {
            bytemuck::cast_slice::<u8, u32>(&mapped[slot_dna_end as usize..]).to_vec()
        } else {
            Vec::new()
        };
        drop(mapped);
        staging.unmap();
        self.io.downloaded_bytes += bytes;
        Ok((
            words, bodies, flights, private_vm, peer_state, shot_taste, slot_dna, slot_ext, scents,
            overlay,
        ))
    }
}

fn encode_programs(
    config: &ResidentConfig,
    genomes: &[ResidentGenome],
) -> Result<Vec<i32>, EngineError> {
    if config.mutable_dna {
        Ok(genome::compile_turbo_forgiving(genomes))
    } else if config.native_virtual_shots {
        genome::compile_virtual_shots(genomes)
    } else if config.native_actuation_shot {
        genome::compile_actuation_shots(genomes)
    } else if config.native_peer_ports {
        genome::compile_peer_ports(genomes)
    } else if config.native_private_vm {
        genome::compile_private_vm(genomes)
    } else if config.native_fixed_ports {
        genome::compile_fixed_ports(genomes)
    } else {
        genome::compile(genomes)
    }
}

pub(crate) fn compile_turbo_programs(genomes: &[ResidentGenome]) -> Result<Vec<i32>, EngineError> {
    Ok(genome::compile_turbo_forgiving(genomes))
}

pub(crate) fn compile_single_forgiving_dna(dna: &LegacyDna) -> Vec<i32> {
    genome::compile_single_forgiving(dna)
}

pub(crate) fn format_slot_dna_row(row: &[i32]) -> String {
    genome::format_bytecode(row)
}

pub(crate) fn seed_slot_dna(bodies: &[ResidentBody], encoded: &[i32]) -> Vec<i32> {
    let mut arena = vec![0i32; bodies.len() * MUTABLE_DNA_STRIDE];
    for (i, body) in bodies.iter().enumerate() {
        if body.alive == 0 {
            continue;
        }
        let head = body.genome as usize * 6;
        let base = encoded[head] as usize;
        let blocks = (encoded[head + 1] as usize).min(MUTABLE_DNA_MAX_BLOCKS);
        let eye_count = encoded[head + 2];
        let dst = i * MUTABLE_DNA_STRIDE;
        arena[dst] = blocks as i32;
        arena[dst + 1] = eye_count;
        arena[dst + 2..dst + 2 + blocks * 2].copy_from_slice(&encoded[base..base + blocks * 2]);
    }
    arena
}

pub(crate) fn resident_version(config: &ResidentConfig) -> u16 {
    if config.mutable_dna {
        TURBO_MUTABLE_DNA_VERSION
    } else if config.native_virtual_shots {
        NATIVE_VIRTUAL_SHOT_VERSION
    } else if config.native_actuation_shot {
        NATIVE_ACTUATION_SHOT_VERSION
    } else if config.native_peer_ports {
        NATIVE_PEER_PORTS_VERSION
    } else if config.native_private_vm {
        PRIVATE_NATIVE_VM_VERSION
    } else if config.native_fixed_ports {
        FIXED_NATIVE_PORTS_VERSION
    } else if config.native_snapshot_contacts && config.native_brownian_inertia {
        NATIVE_JOINT_PHASES_VERSION
    } else if config.native_brownian_inertia {
        NATIVE_BROWNIAN_INERTIA_VERSION
    } else if config.native_snapshot_contacts {
        NATIVE_SNAPSHOT_CONTACT_VERSION
    } else if config.native_photosynthesis {
        NATIVE_PHOTOSYNTHESIS_VERSION
    } else {
        VERSION
    }
}

fn validate(checkpoint: &ResidentCheckpoint) -> Result<(), EngineError> {
    let ResidentCheckpoint {
        version,
        config: c,
        genomes,
        bodies,
        ..
    } = checkpoint;
    if *version != resident_version(c)
        || genomes.is_empty()
        || genomes.len() > 64
        || bodies.is_empty()
        || bodies.len() > MAX_CAPACITY
    {
        return Err(reject(
            "checkpoint version/program or slot capacity unsupported",
        ));
    }
    if ![
        c.extent[0],
        c.extent[1],
        c.sight,
        c.bite_reach,
        c.acceleration,
        c.drag,
        c.maximum_speed,
    ]
    .into_iter()
    .all(f32::is_finite)
        || c.extent.into_iter().any(|x| !(8.0..=100_000.).contains(&x))
        || !(0.1..=500.).contains(&c.sight)
        || !(0.1..=c.sight).contains(&c.bite_reach)
        || !(0.0..=1.).contains(&c.drag)
        || !(0.0..=100.).contains(&c.acceleration)
        || !(0.1..=100.).contains(&c.maximum_speed)
        || !(1..=1000).contains(&c.bite_units)
        || !(0..=1000).contains(&c.upkeep)
        || !(0..=1000).contains(&c.photosynthesis)
        || c.mutation_per_million > 1_000_000
    {
        return Err(reject("invalid bounds, costs or probability"));
    }
    if let Some(sun) = c.light_cycle
        && (sun.day_ticks > 32_000
            || sun.dark_ticks > 32_000
            || sun.day_ticks + sun.dark_ticks == 0
            || !(0. ..=1.).contains(&sun.band[0])
            || !(0. ..=1.).contains(&sun.band[1])
            || sun.band[0] >= sun.band[1])
    {
        return Err(reject("invalid resident light cycle"));
    }
    if let Some(native) = c.native_scale
        && (!(1.0..=1000.0).contains(&native.native_units_per_device)
            || !(0.01..=64.0).contains(&native.max_contact_diameter)
            || !(0.0..=1.0).contains(&native.ambient_impulse)
            || native.plant_body_permille > 1000
            || c.geometry == ResidentGeometry::FineHash)
    {
        return Err(reject(
            "native physical scale or its chosen spatial mode is unsupported",
        ));
    }
    if c.chloroplast_budget == ResidentChloroplastBudget::StarterZeroCost {
        if !c.mutable_dna
            && (!crate::world::resident_starter::is_zero_cost_starter_genomes(genomes)
                || !c
                    .native_scale
                    .is_some_and(|s| s.native_units_per_device == 100.))
        {
            return Err(reject(
                "zero-cost chloroplast budget requires the stock Starter programs and scale",
            ));
        }
    } else if checkpoint.environmental_chloroplast_units != 0 {
        return Err(reject(
            "conversion budget cannot contain an environmental chloroplast source",
        ));
    }
    if c.native_photosynthesis
        && !c.mutable_dna
        && (c.chloroplast_budget != ResidentChloroplastBudget::StarterZeroCost
            || c.feeding != ResidentFeeding::NativeEnergyFlight
            || c.extent != [160., 120.]
            || c.photosynthesis != 100
            || c.upkeep != 0
            || !c
                .native_scale
                .is_some_and(|n| n.max_contact_diameter == 10.24 && n.plant_body_permille == 750)
            || c.light_cycle
                != Some(ResidentLightCycle {
                    day_ticks: 1,
                    dark_ticks: 0,
                    band: [0., 1.],
                }))
    {
        return Err(reject(
            "native photosynthesis requires the verified constant daylight Starter physical and resource profile",
        ));
    }
    if c.mutable_dna {
        if checkpoint.slot_dna.len() != bodies.len() * MUTABLE_DNA_STRIDE {
            return Err(reject(
                "mutable DNA checkpoint requires one per-slot bytecode row per body",
            ));
        }
        for (row, body) in checkpoint
            .slot_dna
            .chunks_exact(MUTABLE_DNA_STRIDE)
            .zip(bodies)
        {
            if body.alive == 0 {
                if row[0] != 0 {
                    return Err(reject("inactive slot cannot carry live mutable DNA"));
                }
            } else if !(1..=MUTABLE_DNA_MAX_BLOCKS as i32).contains(&row[0]) {
                return Err(reject("mutable DNA slot block count out of bounds"));
            }
        }
    } else if !checkpoint.slot_dna.is_empty() {
        return Err(reject(
            "non-mutable resident checkpoints cannot carry per-slot mutable DNA",
        ));
    }
    if c.native_snapshot_contacts
        && !c.mutable_dna
        && (!c.native_photosynthesis
            || c.drag != 1.0
            || !(c.maximum_speed > 0.0 && c.maximum_speed <= 0.6)
            || c.geometry == ResidentGeometry::FineHash)
    {
        return Err(reject(
            "native snapshot contacts need the admitted dry stock sunlight physical profile",
        ));
    }
    if c.native_brownian_inertia
        && !c.mutable_dna
        && (!c.native_photosynthesis
            || c.drag != 1.0
            || !c
                .native_scale
                .is_some_and(|scale| scale.ambient_impulse == 0.0025))
    {
        return Err(reject(
            "native plant inertia needs the verified dry stock ambient impulse and daylight profile",
        ));
    }
    if c.native_fixed_ports
        && (c.native_photosynthesis
            || c.native_snapshot_contacts
            || c.native_brownian_inertia
            || c.chloroplast_budget != ResidentChloroplastBudget::EnergyConversion
            || c.geometry == ResidentGeometry::FineHash
            || c.feeding != ResidentFeeding::NativeEnergyFlight
            || c.flight_rule != ResidentFlightRule::StaticNativeDose
            || c.launch_phase != ResidentLaunchPhase::PostMotion
            || !c
                .native_scale
                .is_some_and(|s| s.native_units_per_device == 100.0))
    {
        return Err(reject(
            "fixed native ports require the separate scaled, swept-packet mixed profile",
        ));
    }
    if c.native_private_vm {
        if !c.native_fixed_ports
            || c.photosynthesis != 0
            || c.upkeep != 0
            || c.mutation_per_million != 0
            || checkpoint.private_vm.len() != bodies.len() * PRIVATE_VM_WORDS
            || checkpoint
                .private_vm
                .chunks_exact(PRIVATE_VM_WORDS)
                .zip(bodies)
                .any(|(r, b)| {
                    r[..60].iter().any(|x| !(-32000..=32000).contains(x))
                        || r[60..].iter().any(|&x| x != 0)
                        || (b.alive == 0 && r.iter().any(|&x| x != 0))
                })
            || bodies.iter().any(|b| {
                b.energy > 32000
                    || b.stock > 320000
                    || b.allele_delta != 0
                    || b.lineage_mutations != 0
            })
        {
            return Err(reject(
                "invalid resident private-memory arena, role profile, or native physical caps",
            ));
        }
    } else if !checkpoint.private_vm.is_empty() {
        return Err(reject(
            "older resident checkpoints cannot carry a private VM arena",
        ));
    }
    if c.native_peer_ports {
        if !c.native_private_vm
            || c.native_cold_senses
            || checkpoint.peer_state.len() != bodies.len()
            || checkpoint
                .peer_state
                .iter()
                .zip(bodies)
                .enumerate()
                .any(|(slot, (p, actor))| {
                    p.touch > 31
                        || (p.touch != 0 && p.touch & 1 == 0)
                        || !(-32000..=32000).contains(&p.out1)
                        || !(-32000..=32000).contains(&p.in1)
                        || (actor.alive == 0 && *p != ResidentPeerState::default())
                        || if let Some(other) = p.source_slot.checked_sub(1).map(|x| x as usize) {
                            other == slot
                                || !bodies.get(other).is_some_and(|b| {
                                    b.alive != 0
                                        && b.generation == p.source_generation
                                        && checkpoint.peer_state[other].out1 == p.in1
                                })
                        } else {
                            p.source_generation != 0 || p.in1 != 0
                        }
                })
        {
            return Err(reject(
                "invalid resident peer publication mode or checkpointed identity",
            ));
        }
    } else if !checkpoint.peer_state.is_empty() {
        return Err(reject("older resident checkpoints cannot carry peer ports"));
    }
    if c.native_virtual_shots {
        if !c.native_actuation_shot
            || checkpoint.shot_taste.len() != bodies.len()
            || checkpoint.shot_taste.iter().zip(bodies).any(|(t, b)| {
                t.iter().any(|&k| {
                    if b.alive == 0 {
                        k != 0
                    } else {
                        !matches!(k, 0 | -1 | -2) && !genome::virtual_sink(k)
                    }
                })
            })
        {
            return Err(reject("invalid virtual shot mode or saved taste"));
        }
    } else if !checkpoint.shot_taste.is_empty()
        || checkpoint.actuation_totals.protected != 0
        || checkpoint.actuation_totals.flavor_only != 0
    {
        return Err(reject(
            "old profiles cannot carry optional typed virtual effects",
        ));
    }
    if c.native_actuation_shot {
        if !c.native_peer_ports
            || c.actuation_shot_cost > 64
            || u64::from(checkpoint.actuation_totals.delivered)
                + u64::from(checkpoint.actuation_totals.competing)
                + u64::from(checkpoint.actuation_totals.expired)
                + u64::from(checkpoint.actuation_totals.protected)
                + u64::from(checkpoint.actuation_totals.flavor_only)
                + checkpoint.flights.iter().filter(|f| f.phase == 3).count() as u64
                != u64::from(checkpoint.actuation_totals.launched)
            || u64::from(checkpoint.actuation_totals.expense)
                > u64::from(c.actuation_shot_cost) * u64::from(checkpoint.actuation_totals.launched)
        {
            return Err(reject("invalid resident actuation shot profile or ledger"));
        }
    } else if c.actuation_shot_cost != 0 || !checkpoint.actuation_totals.is_empty() {
        return Err(reject(
            "older resident checkpoints cannot carry actuation shots or expense",
        ));
    }
    if c.native_cold_senses
        && (c.chloroplast_budget != ResidentChloroplastBudget::StarterZeroCost
            || c.feeding != ResidentFeeding::NativeEnergyFlight)
    {
        return Err(reject(
            "native cold sensory publication is scoped to matched stock Starter with device flight",
        ));
    }
    if c.feeding == ResidentFeeding::NativeEnergyFlight {
        if !c.native_scale.is_some_and(|s| {
            s.native_units_per_device >= 50.
                && c.sight + s.max_contact_diameter >= 6. + s.max_contact_diameter * 0.5
        }) || c.geometry == ResidentGeometry::FineHash
            || c.maximum_speed > 1.
            || c.extent[0].min(c.extent[1]) < 32.
        {
            return Err(reject(
                "native energy flight requires the bounded scaled stock profile",
            ));
        }
        let mut prior = None;
        for p in &checkpoint.flights {
            let valid_phase = (1..=3).contains(&p.phase)
                || (c.mutable_dna && (4..=6).contains(&p.phase));
            if p.slot as usize >= bodies.len() * FLIGHT_DEPTH
                || prior.is_some_and(|slot| p.slot <= slot)
                || p.owner as usize >= bodies.len()
                || !valid_phase
                || (p.phase == 3
                    && (!c.native_actuation_shot
                        || p.owner as usize != p.slot as usize % bodies.len()
                        || p.owner_generation > bodies[p.owner as usize].generation
                        || if c.native_virtual_shots {
                            !genome::virtual_sink(p.nominal_power)
                        } else {
                            p.nominal_power != 1
                        }
                        || !(-32000..=32000).contains(&p.payload)
                        || p.initial_ticks > 13))
                || !(1..=22).contains(&p.ticks_left)
                || p.initial_ticks < p.ticks_left
                || p.initial_ticks > 22
                || (p.phase != 3 && !(0..=1000).contains(&p.payload))
                || (p.phase != 3 && !(0..=1000).contains(&p.nominal_power))
                || (p.phase == 1 && p.payload != 0)
                || (p.phase == 2 && p.payload == 0)
                || p.position
                    .iter()
                    .zip(c.extent)
                    .any(|(x, end)| !(0.0..end).contains(x))
                || p.velocity.iter().any(|x| !x.is_finite() || x.abs() > 5.)
            {
                return Err(reject("invalid checkpointed energy flight"));
            }
            prior = Some(p.slot);
        }
    } else if !checkpoint.flights.is_empty()
        || checkpoint.flight_totals != ResidentFlightTotals::default()
        || c.flight_rule != ResidentFlightRule::StaticLinear
        || c.launch_phase != ResidentLaunchPhase::CurrentCut
    {
        return Err(reject(
            "checkpointed transport not admitted in stock-bite mode",
        ));
    }
    for b in bodies {
        if b.alive > 1
            || b.genome as usize >= genomes.len()
            || !(0..=MAX_BODY_UNITS).contains(&b.energy)
            || !(0..=MAX_BODY_UNITS).contains(&b.stock)
            || !b.heading.is_finite()
            || b.heading.abs() > 10000.
            || b.position
                .iter()
                .zip(c.extent)
                .any(|(x, last)| !(0.0..last).contains(x))
            || b.velocity.iter().any(|x| !x.is_finite() || x.abs() > 1000.)
            || !(-10..=10).contains(&b.allele_delta)
            || !(0..=32_000).contains(&b.chloroplasts)
            || !(0..=2_000).contains(&b.slime_tenths)
            || !(0..=32_000).contains(&b.waste)
            || !b.radius.is_finite()
            || b.radius < 0.0
            || ((!c.native_photosynthesis || b.alive == 0 || !genomes[b.genome as usize].autotroph)
                && b.radius_pad != 0)
            || (c.native_photosynthesis
                && (b.radius_pad as u16 == 0x8000
                    || (b.radius_pad >> 16) == 0x8000
                    || b.age > 1_000_000))
            || c.native_scale.is_some_and(|n| {
                b.alive == 1 && (b.radius == 0.0 || b.radius * 2.0 > n.max_contact_diameter)
            })
        {
            return Err(reject("invalid native-slice body"));
        }
        // The ordinary native allocator's initial live generation is 0;
        // alive is the authority tag, independent of the generation value.
        if b.alive == 0
            && (b.energy != 0 || b.stock != 0 || b.chloroplasts != 0 || b.slime_tenths != 0)
        {
            return Err(reject("inactive slot has material stock"));
        }
    }
    Ok(())
}

fn init(
    device: &wgpu::Device,
    label: &str,
    contents: &[u8],
    usage: wgpu::BufferUsages,
) -> wgpu::Buffer {
    device.create_buffer_init(&wgpu::util::BufferInitDescriptor {
        label: Some(label),
        contents,
        usage,
    })
}
fn scratch(device: &wgpu::Device, label: &str, size: u64) -> wgpu::Buffer {
    device.create_buffer(&wgpu::BufferDescriptor {
        label: Some(label),
        size,
        usage: wgpu::BufferUsages::STORAGE,
        mapped_at_creation: false,
    })
}
fn entry(binding: u32, read_only: bool) -> wgpu::BindGroupLayoutEntry {
    wgpu::BindGroupLayoutEntry {
        binding,
        visibility: wgpu::ShaderStages::COMPUTE,
        ty: wgpu::BindingType::Buffer {
            ty: wgpu::BufferBindingType::Storage { read_only },
            has_dynamic_offset: false,
            min_binding_size: None,
        },
        count: None,
    }
}
fn binding(binding: u32, buf: &wgpu::Buffer) -> wgpu::BindGroupEntry<'_> {
    wgpu::BindGroupEntry {
        binding,
        resource: buf.as_entire_binding(),
    }
}
