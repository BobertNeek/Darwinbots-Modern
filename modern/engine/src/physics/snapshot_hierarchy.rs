//! Conservative admission and reusable device resources for the hierarchy opt-in.
use super::*;

pub(super) struct Tree {
    shader_layout: wgpu::BindGroupLayout,
    passes: [wgpu::ComputePipeline; 4],
}
pub(super) struct TreeBuffers {
    nodes: wgpu::Buffer,
    count: wgpu::Buffer,
    group: wgpu::BindGroup,
}
impl Tree {
    pub fn new(device: &wgpu::Device) -> Self {
        let shader_layout = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("native hierarchy optics"),
            entries: &[
                storage_layout_entry(0, true),
                storage_layout_entry(1, true),
                storage_layout_entry(2, false),
                storage_layout_entry(3, false),
                storage_layout_entry(4, false),
                storage_layout_entry(5, true),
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
            ],
        });
        let layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("native hierarchy optics"),
            bind_group_layouts: &[Some(&shader_layout)],
            immediate_size: 0,
        });
        let shader = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("native hierarchy optics"),
            source: wgpu::ShaderSource::Wgsl(include_str!("snapshot_hierarchy.wgsl").into()),
        });
        let passes = ["count_nodes", "leaf_prefix", "leaf_scatter", "query"].map(|entry| {
            device.create_compute_pipeline(&wgpu::ComputePipelineDescriptor {
                label: Some(entry),
                layout: Some(&layout),
                module: &shader,
                entry_point: Some(entry),
                compilation_options: Default::default(),
                cache: None,
            })
        });
        Self {
            shader_layout,
            passes,
        }
    }
    pub fn buffers(
        &self,
        d: &wgpu::Device,
        bots: usize,
        inputs: [&wgpu::Buffer; 4],
    ) -> TreeBuffers {
        let [bodies, eyes, roster, hits] = inputs;
        let nodes = storage_upload_buffer(
            d,
            "hierarchy occupancy/radius/key nodes",
            (5461 * 3 + 4096) * 4,
        );
        let leaves = storage_upload_buffer(d, "hierarchy Morton spans", (4097 + bots) * 4);
        let count = d.create_buffer(&wgpu::BufferDescriptor {
            label: Some("hierarchy observer count"),
            size: 16,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let group = d.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("hierarchy occupancy and active slots"),
            layout: &self.shader_layout,
            entries: &[
                buffer_entry(0, bodies),
                buffer_entry(1, eyes),
                buffer_entry(2, &nodes),
                buffer_entry(3, &leaves),
                buffer_entry(4, hits),
                buffer_entry(5, roster),
                buffer_entry(6, &count),
            ],
        });
        TreeBuffers {
            nodes,
            count,
            group,
        }
    }
    pub fn encode(
        &self,
        q: &wgpu::Queue,
        e: &mut wgpu::CommandEncoder,
        b: &TreeBuffers,
        n: u32,
        members: u32,
    ) {
        q.write_buffer(&b.count, 0, bytemuck::cast_slice(&[n, 0, 0, 0]));
        e.clear_buffer(&b.nodes, 0, None);
        for (pipe, groups) in self.passes.iter().zip([
            members.div_ceil(64),
            1,
            members.div_ceil(64),
            n.div_ceil(32),
        ]) {
            let mut p = e.begin_compute_pass(&wgpu::ComputePassDescriptor {
                label: Some("hierarchical optical reduction"),
                timestamp_writes: None,
            });
            p.set_pipeline(pipe);
            p.set_bind_group(0, &b.group, &[]);
            p.dispatch_workgroups(groups, 1, 1);
        }
    }
}

fn bounded(b: [f32; 4]) -> bool {
    (0.0..16000.0).contains(&b[0])
        && (0.0..16000.0).contains(&b[1])
        && (0.0..=512.0).contains(&b[2])
        && (-1.0..=1.0).contains(&b[3])
}
pub(super) fn admit(bodies: &[[f32; 4]], eyes: &[[u32; 10]], grid: &[u32]) -> Option<u32> {
    // Large occupied spans benefit only where a leaf can reject many candidate pairs.
    let cells = (grid.get(2)?.to_owned() as usize).checked_mul(*grid.get(3)? as usize)?;
    let offsets = grid.get(6..7usize.checked_add(cells)?)?;
    let start = (*offsets.first()?) as usize;
    let end = (*offsets.last()?) as usize;
    let members = grid.get(start..end)?;
    let occupied = offsets.windows(2).filter(|p| p[0] < p[1]).count();
    if start != 7 + cells || members.len() < 1536 || members.len() < occupied * 32 {
        return None;
    }
    // Membership (including visible stationary/corpse cues) must come from
    // the same CSR as the sector shader, not from all allocated slot rows.
    if members
        .iter()
        .any(|&slot| !bodies.get(slot as usize).is_some_and(|b| bounded(*b)))
        || bodies.iter().zip(eyes).any(|(b, w)| {
            b[3] >= 0.0
                && (!bounded(*b) || !f32::from_bits(w[0]).is_finite() || w[1] & (1 << 30) != 0)
        })
    {
        return None;
    }
    Some(members.len() as u32)
}
