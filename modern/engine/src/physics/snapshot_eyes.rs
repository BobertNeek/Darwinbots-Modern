//! Opt-in snapshot optics; resources grow geometrically and stay resident.
use super::snapshot_hierarchy::{self, Tree, TreeBuffers};
use super::*;

pub(crate) struct SnapshotEyes {
    pipeline: wgpu::ComputePipeline,
    layout: wgpu::BindGroupLayout,
    buffers: Option<Buffers>,
    hierarchy: Option<Tree>,
    pub(crate) hierarchy_dispatches: u64,
    pub(crate) hierarchy_sector_ticks: u64,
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
    hierarchy: Option<TreeBuffers>,
}

impl SnapshotEyes {
    #[cfg(test)]
    pub(crate) fn new(device: &wgpu::Device) -> Self {
        Self::configured(device, false)
    }
    pub(crate) fn configured(device: &wgpu::Device, hierarchy: bool) -> Self {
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
            hierarchy: hierarchy.then(|| Tree::new(device)),
            hierarchy_dispatches: 0,
            hierarchy_sector_ticks: 0,
            dispatches: 0,
            exact_ticks: 0,
        }
    }

    pub(crate) fn hierarchy_counts(&self) -> Option<(u64, u64)> {
        self.hierarchy
            .as_ref()
            .map(|_| (self.hierarchy_dispatches, self.hierarchy_sector_ticks))
    }

    pub(crate) fn sense(
        &mut self,
        device: &wgpu::Device,
        queue: &wgpu::Queue,
        bodies: &[[f32; 4]],
        eyes: &[[u32; 10]],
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
            || (bots * size_of::<[u32; 10]>()) as u64 > limit
            || (words * 4) as u64 > limit
        {
            return Err(EngineError::Gpu(
                "snapshot optics exceeds binding or dispatch limit".into(),
            ));
        }
        let admitted = self
            .hierarchy
            .as_ref()
            .and_then(|_| snapshot_hierarchy::admit(bodies, eyes, grid));
        if self
            .buffers
            .as_ref()
            .is_none_or(|b| b.bots < bots || b.words < words)
        {
            let bodies = storage_upload_buffer(device, "eye bodies", bots * 16);
            let eyes = storage_upload_buffer(device, "eye geometry", bots * size_of::<[u32; 10]>());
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
            let hierarchy = self
                .hierarchy
                .as_ref()
                .map(|t| t.buffers(device, bots, [&bodies, &eyes, &grid, &hits]));
            self.buffers = Some(Buffers {
                bots,
                words,
                bodies,
                eyes,
                grid,
                hits,
                read,
                group,
                hierarchy,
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
        if let Some(members) = admitted {
            self.hierarchy.as_ref().unwrap().encode(
                queue,
                &mut enc,
                b.hierarchy.as_ref().unwrap(),
                n as u32,
                members,
            );
        } else {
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
        if admitted.is_some() {
            self.hierarchy_dispatches += 1;
        } else if self.hierarchy.is_some() {
            self.hierarchy_sector_ticks += 1;
        }
        Ok(out)
    }
}

impl GpuPhysicsBackend {
    pub(crate) fn snapshot_eyes(
        &mut self,
        bodies: &[[f32; 4]],
        eyes: &[[u32; 10]],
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
    use crate::{SpatialIndex, VmMemory};

    #[test]
    fn snapshot_eye_standard_sector_interval_matches_cpu_across_bearings() {
        let Ok(mut gpu) = GpuPhysicsBackend::new() else {
            eprintln!("No compute adapter: sector interval test not exercised");
            return;
        };
        gpu.snapshot_optics = Some(SnapshotEyes::new(&gpu.device));
        let memory = VmMemory::default();
        let mut bodies = vec![];
        let mut params = vec![];
        let mut expected = vec![];
        for j in 0..8 {
            for i in 0..18 {
                let origin = [i as f32 * 4100., j as f32 * 4100.];
                let heading = (j as f32 - 4.) * 1.4517;
                let angle =
                    heading + (i as f32 * 10.37 - 84.61 + (j % 3) as f32 * 69.).to_radians();
                let (sy, cx) = angle.sin_cos();
                let target = [origin[0] + 320. * cx, origin[1] - 320. * sy];
                let radius = [0., 2., 38., 120.][j % 4];
                bodies.extend([
                    [origin[0], origin[1], 10., 1.],
                    [target[0], target[1], radius, -1.],
                ]);
                params.extend([crate::vision::snapshot_eye_words(&memory, heading), [0; 10]]);
                let v = crate::VisionSnapshot::from_heading(&memory, heading, 1.);
                let mask = v.matching_eyes(origin, target, 10., radius);
                let edge = (origin[0] - target[0]).hypot(origin[1] - target[1]) - 10. - radius;
                let strength = crate::eye_value(1440., edge) as u32;
                expected.push(mask.map(|m| if m { strength } else { 0 }));
            }
        }
        let positions = bodies.iter().map(|v| [v[0], v[1]]).collect::<Vec<_>>();
        let grid = SpatialIndex::build(&positions, 1000.);
        let rows = gpu
            .snapshot_eyes(&bodies, &params, &grid.snapshot_eye_grid(120.).unwrap())
            .unwrap();
        for (pair, want) in expected.into_iter().enumerate() {
            assert_eq!(rows[pair * 2].map(|key| key >> 16), want, "pair {pair}");
            assert_eq!(rows[pair * 2 + 1], [0; 9]);
        }
    }

    #[test]
    fn snapshot_eye_kernel_packed_cones_preserve_native_geometry_and_raw_width_gate() {
        let Ok(mut gpu) = GpuPhysicsBackend::new() else {
            eprintln!("No compute adapter: packed cone test not exercised");
            return;
        };
        gpu.snapshot_optics = Some(SnapshotEyes::new(&gpu.device));
        // Angles/widths, raw heading, asymmetric/negative native cells, night range,
        // and two sums whose normalized eye settings alone can't reconstruct the
        // original scan gate. One candidate makes CPU feature comparison unambiguous.
        for (heading, daylight, target, dirs, widths) in [
            (0., 1., [1600., 0.], [0; 9], [0, 0, 0, 0, -34, 0, 0, 0, 0]),
            (0., 1., [1600., 0.], [0; 9], [34, 0, 0, 0, -34, 0, 0, 0, 0]),
            (std::f32::consts::PI, 0.8, [-500., 12.], [0; 9], [0; 9]),
            (
                0.8,
                0.77,
                [-130., -100.],
                [-32768, 32767, -630, -2512, 0, 629, 1256, 83, 2300],
                [37, 0, -1200, 1256, 32767, -32768, 150, -1260, 115],
            ),
            (-1.57, 1., [20., 400.], [0; 9], [0; 9]),
        ] {
            let mut memory = VmMemory::default();
            for i in 0..9 {
                memory.restore_native_cell(521 + i, dirs[i as usize]);
                memory.restore_native_cell(531 + i, widths[i as usize]);
            }
            let vision = crate::VisionSnapshot::from_heading(&memory, heading, daylight);
            let bodies = [[0., 0., 5., daylight], [target[0], target[1], 5., -1.]];
            let words = [
                crate::vision::snapshot_eye_words(&memory, heading),
                [0u32; 10],
            ];
            let grid = SpatialIndex::build(&[[0., 0.], target], 1000.);
            let rows = gpu
                .snapshot_eyes(&bodies, &words, &grid.snapshot_eye_grid(5.).unwrap())
                .unwrap();
            let edge = (target[0].hypot(target[1]) - 10.).max(0.);
            let matches = vision.matching_eyes([0., 0.], target, 5., 5.);
            for i in 0..9 {
                let expected = if edge <= vision.native_target_range(daylight) && matches[i] {
                    crate::eye_value(vision.eyes[i].range, edge)
                } else {
                    0
                };
                assert_eq!(
                    (rows[0][i] >> 16) as i32,
                    expected,
                    "eye={i}, target={target:?}, heading={heading}, widths={widths:?}"
                );
                if expected > 0 {
                    assert_eq!(rows[0][i] & 65535, 65534);
                }
            }
        }
    }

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
            [-2500., -1000., 5., 1.],
            [-2300., -1000., 5., -1.],
            [-2700., -1000., 5., -1.],
            [-2490., -1000., 5., -1.], // hidden/nonexistent
            [-2300., -1000., 5., -1.],
            [1000., 1000., 5., 1.], // isolated
        ];
        let active = [true, true, true, false, true, true];
        let eyes = vec![crate::vision::snapshot_eye_words(&VmMemory::default(), 0.0); bodies.len()];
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
