//! Opt-in snapshot optics; resources grow geometrically and stay resident.
use super::*;

pub(crate) struct SnapshotEyes {
    pipeline: wgpu::ComputePipeline,
    layout: wgpu::BindGroupLayout,
    buffers: Option<Buffers>,
    pub(crate) dispatches: u64,
    pub(crate) exact_ticks: u64,
}

struct Buffers {
    bots: usize,
    words: usize,
    bodies: wgpu::Buffer,
    eyes: wgpu::Buffer,
    grid: wgpu::Buffer,
    hits: wgpu::Buffer,
    read: wgpu::Buffer,
    group: wgpu::BindGroup,
}

impl SnapshotEyes {
    pub(crate) fn new(device: &wgpu::Device) -> Self {
        let layout = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("native snapshot eyes"),
            entries: &[
                storage_layout_entry(0, true),
                storage_layout_entry(1, true),
                storage_layout_entry(2, true),
                storage_layout_entry(3, false),
            ],
        });
        let pl = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("native snapshot eyes"),
            bind_group_layouts: &[Some(&layout)],
            immediate_size: 0,
        });
        let shader = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("native snapshot eyes"),
            source: wgpu::ShaderSource::Wgsl(include_str!("snapshot_eyes.wgsl").into()),
        });
        let pipeline = device.create_compute_pipeline(&wgpu::ComputePipelineDescriptor {
            label: Some("native snapshot eyes"),
            layout: Some(&pl),
            module: &shader,
            entry_point: Some("main"),
            compilation_options: Default::default(),
            cache: None,
        });
        Self {
            pipeline,
            layout,
            buffers: None,
            dispatches: 0,
            exact_ticks: 0,
        }
    }

    pub(crate) fn sense(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        bodies: &[[f32; 4]],
        eyes: &[[[f32; 3]; 9]],
        grid: &[u32],
    ) -> Result<Vec<[u32; 9]>, EngineError> {
        let n = bodies.len();
        let bots = n.next_power_of_two();
        let words = grid.len().next_power_of_two();
        let limits = device.limits();
        let limit = limits
            .max_buffer_size
            .min(u64::from(limits.max_storage_buffer_binding_size));
        if n == 0
            || n > 65535
            || n as u32 > limits.max_compute_workgroups_per_dimension
            || (bots * 108) as u64 > limit
            || (words * 4) as u64 > limit
        {
            return Err(EngineError::Gpu(
                "snapshot optics exceeds binding or dispatch limit".into(),
            ));
        }
        if self
            .buffers
            .as_ref()
            .is_none_or(|b| b.bots < bots || b.words < words)
        {
            let bodies = storage_upload_buffer(device, "eye bodies", bots * 16);
            let eyes = storage_upload_buffer(device, "eye geometry", bots * 108);
            let grid = storage_upload_buffer(device, "eye spatial rows", words * 4);
            let make = |label, usage| {
                device.create_buffer(&wgpu::BufferDescriptor {
                    label: Some(label),
                    size: (bots * 36) as u64,
                    usage,
                    mapped_at_creation: false,
                })
            };
            let hits = make(
                "eye results",
                wgpu::BufferUsages::STORAGE | wgpu::BufferUsages::COPY_SRC,
            );
            let read = make(
                "eye readback",
                wgpu::BufferUsages::MAP_READ | wgpu::BufferUsages::COPY_DST,
            );
            let group = device.create_bind_group(&wgpu::BindGroupDescriptor {
                label: Some("eye bindings"),
                layout: &self.layout,
                entries: &[
                    buffer_entry(0, &bodies),
                    buffer_entry(1, &eyes),
                    buffer_entry(2, &grid),
                    buffer_entry(3, &hits),
                ],
            });
            self.buffers = Some(Buffers {
                bots,
                words,
                bodies,
                eyes,
                grid,
                hits,
                read,
                group,
            });
        }
        let b = self.buffers.as_ref().unwrap();
        queue.write_buffer(&b.bodies, 0, bytemuck::cast_slice(bodies));
        queue.write_buffer(&b.eyes, 0, bytemuck::cast_slice(eyes));
        queue.write_buffer(&b.grid, 0, bytemuck::cast_slice(grid));
        let bytes = (n * 36) as u64;
        let mut enc = device.create_command_encoder(&wgpu::CommandEncoderDescriptor {
            label: Some("native snapshot optics"),
        });
        {
            let mut pass = enc.begin_compute_pass(&wgpu::ComputePassDescriptor {
                label: Some("eye pair math & reduction"),
                timestamp_writes: None,
            });
            pass.set_pipeline(&self.pipeline);
            pass.set_bind_group(0, &b.group, &[]);
            pass.dispatch_workgroups(n as u32, 1, 1);
        }
        enc.copy_buffer_to_buffer(&b.hits, 0, &b.read, 0, bytes);
        queue.submit(Some(enc.finish()));
        let slice = b.read.slice(..bytes);
        let (tx, rx) = mpsc::channel();
        slice.map_async(wgpu::MapMode::Read, move |r| {
            let _ = tx.send(r);
        });
        device
            .poll(wgpu::PollType::wait_indefinitely())
            .map_err(|e| EngineError::Gpu(e.to_string()))?;
        rx.recv()
            .map_err(|e| EngineError::Gpu(e.to_string()))?
            .map_err(|e| EngineError::Gpu(e.to_string()))?;
        let out = bytemuck::cast_slice::<u8, [u32; 9]>(&slice.get_mapped_range()).to_vec();
        b.read.unmap();
        self.dispatches += 1;
        Ok(out)
    }
}

impl GpuPhysicsBackend {
    pub(crate) fn snapshot_eyes(
        &mut self,
        bodies: &[[f32; 4]],
        eyes: &[[[f32; 3]; 9]],
        grid: &[u32],
    ) -> Result<Vec<[u32; 9]>, EngineError> {
        self.snapshot_optics
            .as_mut()
            .expect("snapshot optics selected")
            .sense(&self.device, &self.queue, bodies, eyes, grid)
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::{SpatialIndex, VisionSnapshot, VmMemory};

    #[test]
    fn snapshot_eye_kernel_resolves_front_rear_ties_holes_range_and_overlap() {
        let Ok(mut gpu) = GpuPhysicsBackend::new() else {
            eprintln!("No compute adapter: snapshot device test not exercised");
            return;
        };
        gpu.snapshot_optics = Some(SnapshotEyes::new(&gpu.device));
        // Packed grid origin is negative and there is an empty slot inside
        // the slot range. Equal-strength front targets must never race.
        let mut bodies = vec![
            [-2500., -1000., 5., 1440.],
            [-2300., -1000., 5., -1.],
            [-2700., -1000., 5., -1.],
            [-2490., -1000., 5., -1.], // hidden/nonexistent
            [-2300., -1000., 5., -1.],
            [1000., 1000., 5., 1440.], // isolated
        ];
        let active = [true, true, true, false, true, true];
        let eye = VisionSnapshot::from_memory(&VmMemory::default(), 0);
        let eyes = vec![
            eye.eyes
                .map(|e| [e.center_radians, e.half_width_radians, e.range]);
            bodies.len()
        ];
        let run = |gpu: &mut GpuPhysicsBackend, bodies: &[[f32; 4]]| {
            let positions = bodies.iter().map(|b| [b[0], b[1]]).collect::<Vec<_>>();
            let mut grid = SpatialIndex::default();
            grid.rebuild_from_soa(&positions, &active, 1000.);
            gpu.snapshot_eyes(bodies, &eyes, &grid.snapshot_eye_grid(5.).unwrap())
                .unwrap()
        };
        let rows = run(&mut gpu, &bodies);
        assert_eq!(
            rows[0][4],
            (crate::eye_value(1440., 190.) as u32) << 16 | (65535 - 1)
        );
        for (i, hit) in rows[0].iter().enumerate() {
            if i != 4 {
                assert_eq!(*hit, 0)
            }
        }
        assert_eq!(rows[5], [0; 9]);
        assert_eq!(rows, run(&mut gpu, &bodies));
        // At identical centers, all cones receive a bounded contact strength.
        bodies[2][0] = -2500.;
        assert_eq!(run(&mut gpu, &bodies)[0], [(32000 << 16) | (65535 - 2); 9]);
        assert_eq!(gpu.snapshot_optics.as_ref().unwrap().dispatches, 3);
    }
}
