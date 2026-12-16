//! Actual committed flight positions, prepared only on a display request.
//! No simulation state, clock, scheduling or per-tick readback.
use super::{EngineError, GpuAdapterReceipt, ResidentFrame, ResidentIo, ResidentWorld};
use serde::Serialize;

const DRAW_ROWS: usize = 1024;
const ROW_WORDS: usize = 7;
pub(super) const DRAW_BYTES: u64 = ((1 + ROW_WORDS * DRAW_ROWS) * 4) as u64;

#[derive(Clone, Debug, PartialEq, Serialize)]
pub(crate) struct LabPacket {
    pub phase: u32,
    pub owner: u32,
    pub generation: u32,
    pub position: [f32; 2],
    pub velocity: [f32; 2],
}

#[derive(Debug, Serialize)]
pub(crate) struct LabAdapter {
    pub name: String,
    pub backend: String,
    pub device_type: String,
}
impl From<&GpuAdapterReceipt> for LabAdapter {
    fn from(adapter: &GpuAdapterReceipt) -> Self {
        Self {
            name: adapter.name.clone(),
            backend: adapter.backend.clone(),
            device_type: adapter.device_type.clone(),
        }
    }
}
#[derive(Debug, Serialize)]
pub(crate) struct LabFrame {
    pub frame: ResidentFrame,
    pub packets: Vec<LabPacket>,
    /// Total live device packets before drawing limit.
    pub live_packets: u32,
    pub adapter: LabAdapter,
    pub io: ResidentIo,
    #[serde(skip)]
    pub slot_ext: Vec<i32>,
    #[serde(skip)]
    pub scents: Vec<i32>,
}

pub(super) struct Projection {
    pub(super) data: wgpu::Buffer,
    pipeline: wgpu::ComputePipeline,
    bindings: wgpu::BindGroup,
    groups: u32,
}

impl Projection {
    pub(super) fn new(world: &ResidentWorld) -> Result<Self, EngineError> {
        if world.flight_capacity == 0 {
            return Err(EngineError::Invariant(
                "resident lab requires live native flight support".into(),
            ));
        }
        let d = &world.program.device;
        let scope = d.push_error_scope(wgpu::ErrorFilter::Validation);
        let data = d.create_buffer(&wgpu::BufferDescriptor {
            label: Some("bounded read-only resident lab flight projection"),
            size: DRAW_BYTES,
            usage: wgpu::BufferUsages::STORAGE
                | wgpu::BufferUsages::COPY_SRC
                | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let shader = d.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("resident display-only flight compaction"),
            source: wgpu::ShaderSource::Wgsl(include_str!("lab_display.wgsl").into()),
        });
        let pipe = d.create_compute_pipeline(&wgpu::ComputePipelineDescriptor {
            label: Some("resident commit-only display projection"),
            layout: None,
            module: &shader,
            entry_point: Some("project_flights"),
            compilation_options: Default::default(),
            cache: None,
        });
        let bindings = d.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("resident display read-only bindings"),
            layout: &pipe.get_bind_group_layout(0),
            entries: &[
                wgpu::BindGroupEntry {
                    binding: 0,
                    resource: world.control.as_entire_binding(),
                },
                // Exclude the trailing material ledger from arrayLength and bank indices.
                wgpu::BindGroupEntry {
                    binding: 1,
                    resource: wgpu::BindingResource::Buffer(wgpu::BufferBinding {
                        buffer: &world.transport,
                        offset: 0,
                        size: wgpu::BufferSize::new(
                            (world.flight_capacity
                                * 2
                                * std::mem::size_of::<super::ResidentFlight>())
                                as u64,
                        ),
                    }),
                },
                wgpu::BindGroupEntry {
                    binding: 2,
                    resource: data.as_entire_binding(),
                },
            ],
        });
        if let Some(error) = pollster::block_on(scope.pop()) {
            return Err(EngineError::Gpu(error.to_string()));
        }
        Ok(Self {
            data,
            pipeline: pipe,
            bindings,
            groups: (world.flight_capacity as u32).div_ceil(64),
        })
    }

    pub(super) fn record(&self, enc: &mut wgpu::CommandEncoder) {
        enc.clear_buffer(&self.data, 0, Some(4));
        let mut pass = enc.begin_compute_pass(&wgpu::ComputePassDescriptor {
            label: Some("copy committed resident flights for painting, never a tick"),
            timestamp_writes: None,
        });
        pass.set_pipeline(&self.pipeline);
        pass.set_bind_group(0, &self.bindings, &[]);
        pass.dispatch_workgroups(self.groups, 1, 1);
    }
}

pub(super) fn decode(
    words: &[u32],
    scale: f32,
    max_flights: usize,
) -> Result<(u32, Vec<LabPacket>), EngineError> {
    let Some(&total) = words.first().filter(|x| **x as usize <= max_flights) else {
        return Err(EngineError::Gpu("invalid resident lab flight count".into()));
    };
    let take = (total as usize).min(DRAW_ROWS);
    let supplied = words
        .get(1..1 + take * ROW_WORDS)
        .ok_or_else(|| EngineError::Gpu("truncated resident lab flight projection".into()))?;
    let mut packets = Vec::with_capacity(take);
    for row in supplied.chunks_exact(ROW_WORDS) {
        let xyz = [row[3], row[4], row[5], row[6]].map(|x| f32::from_bits(x) * scale);
        if !matches!(row[0], 1 | 2 | 4 | 5 | 6) || !xyz.iter().all(|v| v.is_finite()) {
            return Err(EngineError::Gpu(
                "invalid current resident lab flight row".into(),
            ));
        }
        packets.push(LabPacket {
            phase: row[0],
            owner: row[1],
            generation: row[2],
            position: [xyz[0], xyz[1]],
            velocity: [xyz[2], xyz[3]],
        });
    }
    Ok((total, packets))
}
