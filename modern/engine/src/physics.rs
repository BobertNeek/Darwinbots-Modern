use crate::EngineError;
use bytemuck::{Pod, Zeroable};
use std::sync::mpsc;

fn gpu_grid_extent(world_size: [f32; 2], cell_size: f32) -> [u32; 2] {
    world_size.map(|axis| (axis / cell_size).ceil().max(1.0) as u32)
}

fn validate_gpu_grid_extent(
    extent: [u32; 2],
    max_workgroups: u32,
    max_storage_bytes: u64,
) -> Result<(), EngineError> {
    let cells = u64::from(extent[0]) * u64::from(extent[1]);
    if cells.div_ceil(64) > u64::from(max_workgroups) {
        return Err(EngineError::Gpu(
            "Field size exceeds the compute device's sensing dispatch limit.".into(),
        ));
    }
    let offset_bytes = (cells + 1)
        .checked_next_power_of_two()
        .and_then(|offsets| offsets.checked_mul(std::mem::size_of::<u32>() as u64));
    if offset_bytes.is_none_or(|bytes| bytes > max_storage_bytes) {
        return Err(EngineError::Gpu(
            "Field size exceeds the compute device's sensing buffer limit.".into(),
        ));
    }
    Ok(())
}

mod collision;
mod environment;
mod movement;
mod snapshot_eyes;
mod snapshot_hierarchy;

pub(crate) use collision::{
    moving_circle_fraction, native_dot, native_full_magnitude, native_magnitude, native_scalar,
    resolve_collisions, resolve_native_collisions, segment_aabb_fraction, segment_circle_fraction,
};
pub(crate) use environment::{
    apply_angular_damping, apply_resistance, apply_static_friction, apply_uncapped_resistance,
    brownian_rotation, environment_impulse, fluid_added_mass, integrate_body,
    mutual_gravity_impulses,
};
pub(crate) use movement::{
    MovementInput, MovementState, apply_voluntary_impulse, derived_mass, voluntary_cost_magnitude,
};

#[repr(C)]
#[derive(Clone, Copy, bytemuck::Pod, bytemuck::Zeroable)]
struct GpuSenseParticle {
    position: [f32; 2],
    velocity: [f32; 2],
    slot: u32,
    alive: u32,
    energy: i32,
    radius: f32,
}

#[repr(C)]
#[derive(Clone, Copy, bytemuck::Pod, bytemuck::Zeroable)]
struct GpuSenseParams {
    count: u32,
    grid_width: u32,
    grid_height: u32,
    _padding: u32,
    cell_size: f32,
    radius_squared: f32,
    world_size: [f32; 2],
}

#[repr(C)]
#[derive(Clone, Copy, bytemuck::Pod, bytemuck::Zeroable)]
struct GpuSenseOutput {
    nearest_slot: u32,
    _padding: u32,
    position: [f32; 2],
    radius: f32,
    color: u32,
    slot: u32,
    _padding2: u32,
}

#[derive(Clone, Debug, PartialEq, serde::Serialize, serde::Deserialize)]
pub struct RenderInstance {
    pub slot: u32,
    pub position: [f32; 2],
    pub radius: f32,
    pub color: u32,
    #[serde(default)]
    pub generation: u32,
    #[serde(default)]
    pub aim: i32,
    #[serde(default = "crate::default_skin")]
    pub skin: [crate::SkinPoint; 4],
    #[serde(default)]
    pub lineage_id: u64,
    #[serde(default)]
    pub vegetable: bool,
}

struct GpuSensingBuffers {
    particle_capacity: usize,
    offset_capacity: usize,
    member_capacity: usize,
    particles: wgpu::Buffer,
    offsets: wgpu::Buffer,
    members: wgpu::Buffer,
    _counts: wgpu::Buffer,
    _cursors: wgpu::Buffer,
    output: wgpu::Buffer,
    params: wgpu::Buffer,
    readback: wgpu::Buffer,
    bind_group: wgpu::BindGroup,
    grid_bind_group: wgpu::BindGroup,
}

impl GpuSensingBuffers {
    fn new(
        device: &wgpu::Device,
        layout: &wgpu::BindGroupLayout,
        grid_layout: &wgpu::BindGroupLayout,
        particle_capacity: usize,
        offset_capacity: usize,
        member_capacity: usize,
    ) -> Self {
        let particle_capacity = particle_capacity.max(1).next_power_of_two();
        let offset_capacity = offset_capacity.max(1).next_power_of_two();
        let member_capacity = member_capacity.max(1).next_power_of_two();
        let particles = storage_upload_buffer(
            device,
            "darwinbots sensing particles",
            particle_capacity * std::mem::size_of::<GpuSenseParticle>(),
        );
        let offsets = storage_upload_buffer(
            device,
            "darwinbots sensing offsets",
            offset_capacity * std::mem::size_of::<u32>(),
        );
        let members = storage_upload_buffer(
            device,
            "darwinbots sensing members",
            member_capacity * std::mem::size_of::<u32>(),
        );
        let counts = storage_upload_buffer(
            device,
            "darwinbots grid counts",
            offset_capacity * std::mem::size_of::<u32>(),
        );
        let cursors = storage_upload_buffer(
            device,
            "darwinbots grid cursors",
            offset_capacity * std::mem::size_of::<u32>(),
        );
        let output_size = (particle_capacity * std::mem::size_of::<GpuSenseOutput>()) as u64;
        let output = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("darwinbots sensing output"),
            size: output_size,
            usage: wgpu::BufferUsages::STORAGE | wgpu::BufferUsages::COPY_SRC,
            mapped_at_creation: false,
        });
        let params = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("darwinbots sensing parameters"),
            size: std::mem::size_of::<GpuSenseParams>() as u64,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let readback = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("darwinbots sensing readback"),
            size: output_size,
            usage: wgpu::BufferUsages::COPY_DST | wgpu::BufferUsages::MAP_READ,
            mapped_at_creation: false,
        });
        let bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("darwinbots sensing bind group"),
            layout,
            entries: &[
                buffer_entry(0, &particles),
                buffer_entry(1, &offsets),
                buffer_entry(2, &members),
                buffer_entry(3, &output),
                buffer_entry(4, &params),
            ],
        });
        let grid_bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("darwinbots grid bind group"),
            layout: grid_layout,
            entries: &[
                buffer_entry(0, &particles),
                buffer_entry(1, &counts),
                buffer_entry(2, &offsets),
                buffer_entry(3, &cursors),
                buffer_entry(4, &members),
                buffer_entry(5, &params),
            ],
        });
        Self {
            particle_capacity,
            offset_capacity,
            member_capacity,
            particles,
            offsets,
            members,
            _counts: counts,
            _cursors: cursors,
            output,
            params,
            readback,
            bind_group,
            grid_bind_group,
        }
    }
}

fn storage_upload_buffer(device: &wgpu::Device, label: &'static str, size: usize) -> wgpu::Buffer {
    device.create_buffer(&wgpu::BufferDescriptor {
        label: Some(label),
        size: size as u64,
        usage: wgpu::BufferUsages::STORAGE | wgpu::BufferUsages::COPY_DST,
        mapped_at_creation: false,
    })
}

fn storage_layout_entry(binding: u32, read_only: bool) -> wgpu::BindGroupLayoutEntry {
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

fn buffer_entry(binding: u32, buffer: &wgpu::Buffer) -> wgpu::BindGroupEntry<'_> {
    wgpu::BindGroupEntry {
        binding,
        resource: buffer.as_entire_binding(),
    }
}

#[derive(Clone, Debug, PartialEq)]
pub struct PhysicsBatch {
    pub positions: Vec<[f32; 2]>,
    pub velocities: Vec<[f32; 2]>,
    pub world_size: [f32; 2],
    pub wrapped_axes: [bool; 2],
    /// DB2 worlds resolve borders before integration and allow a one-cycle overshoot.
    pub apply_world_bounds: bool,
}

pub trait PhysicsBackend {
    fn step(&mut self, batch: &mut PhysicsBatch) -> Result<(), EngineError>;
}

pub(crate) fn organism_radius(body: f32, chloroplasts: f32, fixed_bot_radii: bool) -> f32 {
    if fixed_bot_radii {
        return 60.0;
    }

    let body_radius = organism_body_radius(body);
    (body_radius + (415.0 - body_radius) * chloroplasts / 32_000.0).max(1.0)
}

pub(crate) fn native_organism_radius(body: f32, chloroplasts: f32, fixed_bot_radii: bool) -> f32 {
    if fixed_bot_radii {
        return 60.0;
    }

    // FindRadius stores the body radius in Single, then stores the whole
    // chloroplast adjustment in a second Single assignment.
    let body_radius = f64::from(organism_body_radius(body));
    ((body_radius + (415.0 - body_radius) * f64::from(chloroplasts) / 32_000.0) as f32).max(1.0)
}

pub(crate) fn organism_radius_for_profile(
    body: f32,
    chloroplasts: f32,
    fixed_bot_radii: bool,
    native: bool,
) -> f32 {
    if native {
        native_organism_radius(body, chloroplasts, fixed_bot_radii)
    } else {
        organism_radius(body, chloroplasts, fixed_bot_radii)
    }
}

fn organism_body_radius(body: f32) -> f32 {
    // FindRadius: Log and exponentiation evaluate as Double, then assign Single.
    // PI is a Single constant in the original.
    let body_points = f64::from(body.max(1.0));
    (body_points.ln() * body_points * 905.0 * 3.0 * 0.25 / f64::from(std::f32::consts::PI))
        .powf(1.0 / 3.0) as f32
}

#[derive(Default)]
pub struct CpuPhysicsBackend;

impl PhysicsBackend for CpuPhysicsBackend {
    fn step(&mut self, batch: &mut PhysicsBatch) -> Result<(), EngineError> {
        validate_batch(batch)?;
        for (position, velocity) in batch.positions.iter_mut().zip(&batch.velocities) {
            if batch.apply_world_bounds {
                integrate_body(position, *velocity, batch.world_size, batch.wrapped_axes);
            } else {
                position[0] += velocity[0];
                position[1] += velocity[1];
            }
        }
        Ok(())
    }
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct GpuAdapterReceipt {
    pub name: String,
    pub backend: String,
    pub device_type: String,
}

// Match PhysicsBatch's SoA layout: submit positions and velocities directly, and
// return only the positions the CPU actually consumes. Reuse bindings until growth.
struct IntegrationBuffers {
    capacity: usize,
    positions: wgpu::Buffer,
    velocities: wgpu::Buffer,
    params: wgpu::Buffer,
    readback: wgpu::Buffer,
    bind_group: wgpu::BindGroup,
}

impl IntegrationBuffers {
    fn new(device: &wgpu::Device, layout: &wgpu::BindGroupLayout, capacity: usize) -> Self {
        let size = (capacity * size_of::<[f32; 2]>()) as u64;
        let positions = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("darwinbots integration positions"),
            size,
            usage: wgpu::BufferUsages::STORAGE
                | wgpu::BufferUsages::COPY_SRC
                | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let velocities =
            storage_upload_buffer(device, "darwinbots integration velocities", size as usize);
        let params = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("darwinbots integration parameters"),
            size: size_of::<GpuParams>() as u64,
            usage: wgpu::BufferUsages::UNIFORM | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let readback = device.create_buffer(&wgpu::BufferDescriptor {
            label: Some("darwinbots integration readback"),
            size,
            usage: wgpu::BufferUsages::MAP_READ | wgpu::BufferUsages::COPY_DST,
            mapped_at_creation: false,
        });
        let bind_group = device.create_bind_group(&wgpu::BindGroupDescriptor {
            label: Some("darwinbots integration bindings"),
            layout,
            entries: &[
                buffer_entry(0, &positions),
                buffer_entry(1, &params),
                buffer_entry(2, &velocities),
            ],
        });
        Self {
            capacity,
            positions,
            velocities,
            params,
            readback,
            bind_group,
        }
    }
}

pub struct GpuPhysicsBackend {
    pub(crate) snapshot_optics: Option<snapshot_eyes::SnapshotEyes>,
    adapter_receipt: GpuAdapterReceipt,
    device: wgpu::Device,
    queue: wgpu::Queue,
    pipeline: wgpu::ComputePipeline,
    bind_group_layout: wgpu::BindGroupLayout,
    integration_buffers: Option<IntegrationBuffers>,
    sensing_pipeline: wgpu::ComputePipeline,
    sensing_bind_group_layout: wgpu::BindGroupLayout,
    grid_bind_group_layout: wgpu::BindGroupLayout,
    grid_clear_pipeline: wgpu::ComputePipeline,
    grid_count_pipeline: wgpu::ComputePipeline,
    grid_prefix_pipeline: wgpu::ComputePipeline,
    grid_scatter_pipeline: wgpu::ComputePipeline,
    sensing_buffers: std::sync::Mutex<Option<GpuSensingBuffers>>,
    #[cfg(test)]
    fail_next_submission_for_tests: std::sync::atomic::AtomicBool,
}

// Both compute clients are headless. On Windows, probing every backend starts
// a WGL window thread even when Vulkan wins. Concurrent pond creation and
// teardown can strand that thread while the other instances wait for it.
pub(crate) fn compute_instance() -> wgpu::Instance {
    let descriptor = wgpu::InstanceDescriptor::new_without_display_handle();
    #[cfg(target_os = "windows")]
    let descriptor = wgpu::InstanceDescriptor {
        backends: wgpu::Backends::PRIMARY,
        ..descriptor
    };
    wgpu::Instance::new(descriptor)
}

impl GpuPhysicsBackend {
    pub fn new() -> Result<Self, EngineError> {
        pollster::block_on(Self::new_async())
    }

    async fn new_async() -> Result<Self, EngineError> {
        let instance = compute_instance();
        let adapter = instance
            .request_adapter(&wgpu::RequestAdapterOptions {
                power_preference: wgpu::PowerPreference::HighPerformance,
                compatible_surface: None,
                force_fallback_adapter: false,
            })
            .await
            .map_err(|error| EngineError::GpuUnavailable(error.to_string()))?;
        let adapter_info = adapter.get_info();
        let adapter_receipt = GpuAdapterReceipt {
            name: adapter_info.name,
            backend: format!("{:?}", adapter_info.backend),
            device_type: format!("{:?}", adapter_info.device_type),
        };
        let (device, queue) = adapter
            .request_device(&wgpu::DeviceDescriptor {
                label: Some("darwinbots compute device"),
                ..Default::default()
            })
            .await
            .map_err(|error| EngineError::GpuUnavailable(error.to_string()))?;
        let shader = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("darwinbots physics shader"),
            source: wgpu::ShaderSource::Wgsl(PHYSICS_SHADER.into()),
        });
        let bind_group_layout = device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
            label: Some("darwinbots physics bind group layout"),
            entries: &[
                wgpu::BindGroupLayoutEntry {
                    binding: 0,
                    visibility: wgpu::ShaderStages::COMPUTE,
                    ty: wgpu::BindingType::Buffer {
                        ty: wgpu::BufferBindingType::Storage { read_only: false },
                        has_dynamic_offset: false,
                        min_binding_size: None,
                    },
                    count: None,
                },
                wgpu::BindGroupLayoutEntry {
                    binding: 1,
                    visibility: wgpu::ShaderStages::COMPUTE,
                    ty: wgpu::BindingType::Buffer {
                        ty: wgpu::BufferBindingType::Uniform,
                        has_dynamic_offset: false,
                        min_binding_size: None,
                    },
                    count: None,
                },
                storage_layout_entry(2, true),
            ],
        });
        let pipeline_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("darwinbots physics pipeline layout"),
            bind_group_layouts: &[Some(&bind_group_layout)],
            immediate_size: 0,
        });
        let pipeline = device.create_compute_pipeline(&wgpu::ComputePipelineDescriptor {
            label: Some("darwinbots physics pipeline"),
            layout: Some(&pipeline_layout),
            module: &shader,
            entry_point: Some("main"),
            compilation_options: Default::default(),
            cache: None,
        });
        let sensing_shader = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("darwinbots sensing shader"),
            source: wgpu::ShaderSource::Wgsl(include_str!("sensing.wgsl").into()),
        });
        let sensing_bind_group_layout =
            device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
                label: Some("darwinbots sensing bind group layout"),
                entries: &[
                    storage_layout_entry(0, true),
                    storage_layout_entry(1, true),
                    storage_layout_entry(2, true),
                    storage_layout_entry(3, false),
                    wgpu::BindGroupLayoutEntry {
                        binding: 4,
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
        let sensing_pipeline_layout =
            device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
                label: Some("darwinbots sensing pipeline layout"),
                bind_group_layouts: &[Some(&sensing_bind_group_layout)],
                immediate_size: 0,
            });
        let sensing_pipeline = device.create_compute_pipeline(&wgpu::ComputePipelineDescriptor {
            label: Some("darwinbots sensing pipeline"),
            layout: Some(&sensing_pipeline_layout),
            module: &sensing_shader,
            entry_point: Some("main"),
            compilation_options: Default::default(),
            cache: None,
        });
        let grid_shader = device.create_shader_module(wgpu::ShaderModuleDescriptor {
            label: Some("darwinbots spatial grid shader"),
            source: wgpu::ShaderSource::Wgsl(include_str!("spatial_grid.wgsl").into()),
        });
        let grid_bind_group_layout =
            device.create_bind_group_layout(&wgpu::BindGroupLayoutDescriptor {
                label: Some("darwinbots spatial grid bind group layout"),
                entries: &[
                    storage_layout_entry(0, true),
                    storage_layout_entry(1, false),
                    storage_layout_entry(2, false),
                    storage_layout_entry(3, false),
                    storage_layout_entry(4, false),
                    wgpu::BindGroupLayoutEntry {
                        binding: 5,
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
        let grid_pipeline_layout = device.create_pipeline_layout(&wgpu::PipelineLayoutDescriptor {
            label: Some("darwinbots spatial grid pipeline layout"),
            bind_group_layouts: &[Some(&grid_bind_group_layout)],
            immediate_size: 0,
        });
        let make_grid_pipeline = |label: &'static str, entry: &'static str| {
            device.create_compute_pipeline(&wgpu::ComputePipelineDescriptor {
                label: Some(label),
                layout: Some(&grid_pipeline_layout),
                module: &grid_shader,
                entry_point: Some(entry),
                compilation_options: Default::default(),
                cache: None,
            })
        };
        let grid_clear_pipeline =
            make_grid_pipeline("darwinbots grid clear pipeline", "clear_grid");
        let grid_count_pipeline =
            make_grid_pipeline("darwinbots grid count pipeline", "count_particles");
        let grid_prefix_pipeline =
            make_grid_pipeline("darwinbots grid prefix pipeline", "prefix_offsets");
        let grid_scatter_pipeline =
            make_grid_pipeline("darwinbots grid scatter pipeline", "scatter_members");
        let choice = std::env::var("DB2_GPU_VISION");
        let snapshot_optics =
            matches!(choice.as_deref(), Ok("snapshot" | "hierarchy")).then(|| {
                snapshot_eyes::SnapshotEyes::configured(
                    &device,
                    choice.as_deref() == Ok("hierarchy"),
                )
            });
        Ok(Self {
            snapshot_optics,
            adapter_receipt,
            device,
            queue,
            pipeline,
            integration_buffers: None,
            bind_group_layout,
            sensing_pipeline,
            sensing_bind_group_layout,
            grid_bind_group_layout,
            grid_clear_pipeline,
            grid_count_pipeline,
            grid_prefix_pipeline,
            grid_scatter_pipeline,
            sensing_buffers: std::sync::Mutex::new(None),
            #[cfg(test)]
            fail_next_submission_for_tests: std::sync::atomic::AtomicBool::new(false),
        })
    }

    pub fn adapter_receipt(&self) -> &GpuAdapterReceipt {
        &self.adapter_receipt
    }

    #[cfg(test)]
    pub(crate) fn fail_next_submission_for_tests(&self) {
        self.fail_next_submission_for_tests
            .store(true, std::sync::atomic::Ordering::SeqCst);
    }

    #[cfg(test)]
    fn check_submission_fault_injection(&self) -> Result<(), EngineError> {
        if self
            .fail_next_submission_for_tests
            .swap(false, std::sync::atomic::Ordering::SeqCst)
        {
            return Err(EngineError::Gpu(
                "forced runtime failure after GPU submission and mapping began".into(),
            ));
        }
        Ok(())
    }

    // Preserve the buffer-oriented GPU API used by engine and FFI callers.
    #[allow(clippy::too_many_arguments)]
    pub fn sense_nearest(
        &self,
        positions: &[[f32; 2]],
        alive: &[bool],
        cell_offsets: &[u32],
        cell_members: &[u32],
        grid_size: [u32; 2],
        cell_size: f32,
        radius: f32,
    ) -> Result<Vec<Option<usize>>, EngineError> {
        let velocities = vec![[0.0; 2]; positions.len()];
        self.sense_and_integrate(
            positions,
            &velocities,
            alive,
            cell_offsets,
            cell_members,
            grid_size,
            cell_size,
            radius,
            [f32::MAX, f32::MAX],
        )
        .map(|result| result.0)
    }

    pub fn sense_nearest_gpu_grid(
        &self,
        positions: &[[f32; 2]],
        alive: &[bool],
        world_size: [f32; 2],
        cell_size: f32,
        radius: f32,
    ) -> Result<Vec<Option<usize>>, EngineError> {
        let velocities = vec![[0.0; 2]; positions.len()];
        let energies = vec![0; positions.len()];
        self.sense_integrate_render_gpu_grid(
            positions,
            &velocities,
            &energies,
            alive,
            world_size,
            cell_size,
            radius,
        )
        .map(|result| result.0)
    }

    // Preserve the public GPU buffer contract and its established tuple result.
    #[allow(clippy::too_many_arguments, clippy::type_complexity)]
    pub fn sense_integrate_render_gpu_grid(
        &self,
        positions: &[[f32; 2]],
        velocities: &[[f32; 2]],
        energies: &[i32],
        alive: &[bool],
        world_size: [f32; 2],
        cell_size: f32,
        radius: f32,
    ) -> Result<(Vec<Option<usize>>, Vec<[f32; 2]>, Vec<RenderInstance>), EngineError> {
        let grid_size = gpu_grid_extent(world_size, cell_size);
        self.sense_integrate_render_impl(
            positions,
            velocities,
            energies,
            alive,
            &[],
            &[],
            grid_size,
            cell_size,
            radius,
            world_size,
            None,
            true,
        )
    }

    // Preserve the buffer-oriented GPU API used by engine and FFI callers.
    #[allow(clippy::too_many_arguments)]
    pub fn sense_and_render_gpu_grid(
        &self,
        positions: &[[f32; 2]],
        energies: &[i32],
        radii: &[f32],
        alive: &[bool],
        world_size: [f32; 2],
        cell_size: f32,
        radius: f32,
    ) -> Result<(Vec<Option<usize>>, Vec<RenderInstance>), EngineError> {
        let grid_size = gpu_grid_extent(world_size, cell_size);
        let velocities = vec![[0.0; 2]; positions.len()];
        self.sense_integrate_render_impl(
            positions,
            &velocities,
            energies,
            alive,
            &[],
            &[],
            grid_size,
            cell_size,
            radius,
            world_size,
            Some(radii),
            true,
        )
        .map(|(targets, _, instances)| (targets, instances))
    }

    pub(crate) fn validate_sensing_grid_extent(
        &self,
        world_size: [f32; 2],
        cell_size: f32,
    ) -> Result<(), EngineError> {
        self.validate_sensing_grid(gpu_grid_extent(world_size, cell_size))
    }

    fn validate_sensing_grid(&self, extent: [u32; 2]) -> Result<(), EngineError> {
        let limits = self.device.limits();
        validate_gpu_grid_extent(
            extent,
            limits.max_compute_workgroups_per_dimension,
            limits
                .max_buffer_size
                .min(u64::from(limits.max_storage_buffer_binding_size)),
        )
    }

    // Preserve the public GPU buffer contract and its established tuple result.
    #[allow(clippy::too_many_arguments, clippy::type_complexity)]
    pub fn sense_and_integrate(
        &self,
        positions: &[[f32; 2]],
        velocities: &[[f32; 2]],
        alive: &[bool],
        cell_offsets: &[u32],
        cell_members: &[u32],
        grid_size: [u32; 2],
        cell_size: f32,
        radius: f32,
        world_size: [f32; 2],
    ) -> Result<(Vec<Option<usize>>, Vec<[f32; 2]>), EngineError> {
        let energies = vec![0; positions.len()];
        self.sense_integrate_render(
            positions,
            velocities,
            &energies,
            alive,
            cell_offsets,
            cell_members,
            grid_size,
            cell_size,
            radius,
            world_size,
        )
        .map(|(targets, positions, _)| (targets, positions))
    }

    // Preserve the public GPU buffer contract and its established tuple result.
    #[allow(clippy::too_many_arguments, clippy::type_complexity)]
    pub fn sense_integrate_render(
        &self,
        positions: &[[f32; 2]],
        velocities: &[[f32; 2]],
        energies: &[i32],
        alive: &[bool],
        cell_offsets: &[u32],
        cell_members: &[u32],
        grid_size: [u32; 2],
        cell_size: f32,
        radius: f32,
        world_size: [f32; 2],
    ) -> Result<(Vec<Option<usize>>, Vec<[f32; 2]>, Vec<RenderInstance>), EngineError> {
        self.sense_integrate_render_impl(
            positions,
            velocities,
            energies,
            alive,
            cell_offsets,
            cell_members,
            grid_size,
            cell_size,
            radius,
            world_size,
            None,
            false,
        )
    }

    // Keep the CPU/GPU dispatch inputs explicit so their data flow stays unchanged.
    #[allow(clippy::too_many_arguments, clippy::type_complexity)]
    fn sense_integrate_render_impl(
        &self,
        positions: &[[f32; 2]],
        velocities: &[[f32; 2]],
        energies: &[i32],
        alive: &[bool],
        cell_offsets: &[u32],
        cell_members: &[u32],
        grid_size: [u32; 2],
        cell_size: f32,
        radius: f32,
        world_size: [f32; 2],
        radii: Option<&[f32]>,
        gpu_build_grid: bool,
    ) -> Result<(Vec<Option<usize>>, Vec<[f32; 2]>, Vec<RenderInstance>), EngineError> {
        if positions.is_empty() {
            return Ok((Vec::new(), Vec::new(), Vec::new()));
        }
        if gpu_build_grid {
            self.validate_sensing_grid(grid_size)?;
        }
        let particles: Vec<_> = positions
            .iter()
            .enumerate()
            .map(|(slot, position)| GpuSenseParticle {
                position: *position,
                velocity: velocities.get(slot).copied().unwrap_or([0.0; 2]),
                slot: slot as u32,
                alive: alive.get(slot).copied().unwrap_or(false) as u32,
                energy: energies.get(slot).copied().unwrap_or(0),
                radius: radii
                    .and_then(|values| values.get(slot))
                    .copied()
                    .unwrap_or_else(|| {
                        ((energies.get(slot).copied().unwrap_or(0).max(1) as f32).sqrt() * 0.45)
                            .clamp(2.0, 24.0)
                    }),
            })
            .collect();
        let params = GpuSenseParams {
            count: particles.len() as u32,
            grid_width: grid_size[0],
            grid_height: grid_size[1],
            _padding: 0,
            cell_size,
            radius_squared: radius * radius,
            world_size,
        };
        let sentinel_members = [0u32];
        let members = if cell_members.is_empty() {
            &sentinel_members[..]
        } else {
            cell_members
        };
        let grid_cells = (grid_size[0] as usize).saturating_mul(grid_size[1] as usize);
        let required_offsets = if gpu_build_grid {
            grid_cells + 1
        } else {
            cell_offsets.len()
        };
        let required_members = if gpu_build_grid {
            positions.len().max(1)
        } else {
            members.len()
        };
        let output_size = (particles.len() * std::mem::size_of::<GpuSenseOutput>()) as u64;
        let mut guard = self
            .sensing_buffers
            .lock()
            .map_err(|error| EngineError::Gpu(error.to_string()))?;
        let needs_growth = guard.as_ref().is_none_or(|buffers| {
            buffers.particle_capacity < particles.len()
                || buffers.offset_capacity < required_offsets
                || buffers.member_capacity < required_members
        });
        if needs_growth {
            *guard = Some(GpuSensingBuffers::new(
                &self.device,
                &self.sensing_bind_group_layout,
                &self.grid_bind_group_layout,
                particles.len(),
                required_offsets,
                required_members,
            ));
        }
        let buffers = guard.as_ref().unwrap();
        self.queue
            .write_buffer(&buffers.particles, 0, bytemuck::cast_slice(&particles));
        if !gpu_build_grid {
            self.queue
                .write_buffer(&buffers.offsets, 0, bytemuck::cast_slice(cell_offsets));
            self.queue
                .write_buffer(&buffers.members, 0, bytemuck::cast_slice(members));
        }
        self.queue
            .write_buffer(&buffers.params, 0, bytemuck::bytes_of(&params));
        let mut encoder = self
            .device
            .create_command_encoder(&wgpu::CommandEncoderDescriptor {
                label: Some("darwinbots sensing encoder"),
            });
        if gpu_build_grid {
            for (label, pipeline, workgroups) in [
                (
                    "darwinbots grid clear pass",
                    &self.grid_clear_pipeline,
                    (grid_cells as u32).div_ceil(64),
                ),
                (
                    "darwinbots grid count pass",
                    &self.grid_count_pipeline,
                    params.count.div_ceil(64),
                ),
                ("darwinbots grid prefix pass", &self.grid_prefix_pipeline, 1),
                (
                    "darwinbots grid scatter pass",
                    &self.grid_scatter_pipeline,
                    params.count.div_ceil(64),
                ),
            ] {
                let mut pass = encoder.begin_compute_pass(&wgpu::ComputePassDescriptor {
                    label: Some(label),
                    timestamp_writes: None,
                });
                pass.set_pipeline(pipeline);
                pass.set_bind_group(0, &buffers.grid_bind_group, &[]);
                pass.dispatch_workgroups(workgroups.max(1), 1, 1);
            }
        }
        {
            let mut pass = encoder.begin_compute_pass(&wgpu::ComputePassDescriptor {
                label: Some("darwinbots sensing pass"),
                timestamp_writes: None,
            });
            pass.set_pipeline(&self.sensing_pipeline);
            pass.set_bind_group(0, &buffers.bind_group, &[]);
            pass.dispatch_workgroups(params.count.div_ceil(16), 1, 1);
        }
        encoder.copy_buffer_to_buffer(&buffers.output, 0, &buffers.readback, 0, output_size);
        self.queue.submit(Some(encoder.finish()));
        let slice = buffers.readback.slice(..output_size);
        let (sender, receiver) = mpsc::channel();
        slice.map_async(wgpu::MapMode::Read, move |result| {
            let _ = sender.send(result);
        });
        #[cfg(test)]
        self.check_submission_fault_injection()?;
        self.device
            .poll(wgpu::PollType::wait_indefinitely())
            .map_err(|error| EngineError::Gpu(error.to_string()))?;
        receiver
            .recv()
            .map_err(|error| EngineError::Gpu(error.to_string()))?
            .map_err(|error| EngineError::Gpu(error.to_string()))?;
        let mapped = slice.get_mapped_range();
        let outputs = bytemuck::cast_slice::<u8, GpuSenseOutput>(&mapped);
        let result = outputs
            .iter()
            .map(|output| (output.nearest_slot != u32::MAX).then_some(output.nearest_slot as usize))
            .collect();
        let integrated = outputs.iter().map(|output| output.position).collect();
        let render_instances = outputs
            .iter()
            .enumerate()
            .filter_map(|(index, output)| {
                alive
                    .get(index)
                    .copied()
                    .unwrap_or(false)
                    .then_some(RenderInstance {
                        slot: output.slot,
                        position: output.position,
                        radius: output.radius,
                        color: output.color,
                        generation: 0,
                        aim: 0,
                        skin: crate::default_skin(),
                        lineage_id: 0,
                        vegetable: false,
                    })
            })
            .collect();
        drop(mapped);
        buffers.readback.unmap();
        Ok((result, integrated, render_instances))
    }
}

impl PhysicsBackend for GpuPhysicsBackend {
    fn step(&mut self, batch: &mut PhysicsBatch) -> Result<(), EngineError> {
        validate_batch(batch)?;
        if batch.positions.is_empty() {
            return Ok(());
        }

        let count = batch.positions.len();
        let output_size = size_of_val(batch.positions.as_slice()) as u64;
        let limits = self.device.limits();
        let max_bytes = limits
            .max_buffer_size
            .min(u64::from(limits.max_storage_buffer_binding_size));
        if output_size > max_bytes
            || count.div_ceil(64) > limits.max_compute_workgroups_per_dimension as usize
        {
            return Err(EngineError::Gpu(
                "Population exceeds the compute device's integration limit.".into(),
            ));
        }
        if self
            .integration_buffers
            .as_ref()
            .is_none_or(|b| b.capacity < count)
        {
            let capacity = count
                .next_power_of_two()
                .min((max_bytes / size_of::<[f32; 2]>() as u64) as usize);
            self.integration_buffers = Some(IntegrationBuffers::new(
                &self.device,
                &self.bind_group_layout,
                capacity,
            ));
        }
        let buffers = self.integration_buffers.as_ref().unwrap();
        let params = GpuParams {
            world_size: batch.world_size,
            count: count as u32,
            topology_mask: u32::from(batch.wrapped_axes[0])
                | (u32::from(batch.wrapped_axes[1]) << 1)
                | (u32::from(!batch.apply_world_bounds) << 2),
        };
        self.queue.write_buffer(
            &buffers.positions,
            0,
            bytemuck::cast_slice(&batch.positions),
        );
        self.queue.write_buffer(
            &buffers.velocities,
            0,
            bytemuck::cast_slice(&batch.velocities),
        );
        self.queue
            .write_buffer(&buffers.params, 0, bytemuck::bytes_of(&params));
        let mut encoder = self
            .device
            .create_command_encoder(&wgpu::CommandEncoderDescriptor {
                label: Some("darwinbots physics encoder"),
            });
        {
            let mut pass = encoder.begin_compute_pass(&wgpu::ComputePassDescriptor {
                label: Some("darwinbots physics pass"),
                timestamp_writes: None,
            });
            pass.set_pipeline(&self.pipeline);
            pass.set_bind_group(0, &buffers.bind_group, &[]);
            pass.dispatch_workgroups(params.count.div_ceil(64), 1, 1);
        }
        encoder.copy_buffer_to_buffer(&buffers.positions, 0, &buffers.readback, 0, output_size);
        self.queue.submit(Some(encoder.finish()));

        let slice = buffers.readback.slice(..output_size);
        let (sender, receiver) = mpsc::channel();
        slice.map_async(wgpu::MapMode::Read, move |result| {
            let _ = sender.send(result);
        });
        #[cfg(test)]
        self.check_submission_fault_injection()?;
        self.device
            .poll(wgpu::PollType::wait_indefinitely())
            .map_err(|error| EngineError::Gpu(error.to_string()))?;
        receiver
            .recv()
            .map_err(|error| EngineError::Gpu(error.to_string()))?
            .map_err(|error| EngineError::Gpu(error.to_string()))?;
        let mapped = slice.get_mapped_range();
        batch
            .positions
            .copy_from_slice(bytemuck::cast_slice(&mapped));
        drop(mapped);
        buffers.readback.unmap();
        Ok(())
    }
}

fn validate_batch(batch: &PhysicsBatch) -> Result<(), EngineError> {
    if batch.positions.len() != batch.velocities.len() {
        return Err(EngineError::Gpu(
            "position and velocity counts differ".to_owned(),
        ));
    }
    if batch.positions.len() > u32::MAX as usize {
        return Err(EngineError::Gpu(
            "physics batch exceeds GPU index range".to_owned(),
        ));
    }
    Ok(())
}

#[repr(C)]
#[derive(Clone, Copy, Pod, Zeroable)]
struct GpuParams {
    world_size: [f32; 2],
    count: u32,
    topology_mask: u32,
}

const PHYSICS_SHADER: &str = r#"
struct Params {
    world_size: vec2<f32>,
    count: u32,
    topology_mask: u32,
};

@group(0) @binding(0) var<storage, read_write> positions: array<vec2<f32>>;
@group(0) @binding(2) var<storage, read> velocities: array<vec2<f32>>;
@group(0) @binding(1) var<uniform> params: Params;

@compute @workgroup_size(64)
fn main(@builtin(global_invocation_id) id: vec3<u32>) {
    if (id.x >= params.count) {
        return;
    }
    let next = positions[id.x] + velocities[id.x];
    if ((params.topology_mask & 4u) != 0u) {
        positions[id.x] = next;
        return;
    }
    var integrated = next;
    if ((params.topology_mask & 1u) != 0u) {
        integrated.x = ((next.x % params.world_size.x) + params.world_size.x) % params.world_size.x;
    } else {
        integrated.x = clamp(next.x, 0.0, params.world_size.x);
    }
    if ((params.topology_mask & 2u) != 0u) {
        integrated.y = ((next.y % params.world_size.y) + params.world_size.y) % params.world_size.y;
    } else {
        integrated.y = clamp(next.y, 0.0, params.world_size.y);
    }
    positions[id.x] = integrated;
}
"#;

#[cfg(test)]
mod radius_tests {
    use super::{
        gpu_grid_extent, native_organism_radius, organism_radius, validate_gpu_grid_extent,
    };

    #[test]
    fn live_field_size_checks_dense_gpu_limits_before_grid_allocation() {
        let stock_limit = 65535;
        let stock_buffer = 128 * 1024 * 1024;
        let preset = |size| {
            gpu_grid_extent(
                crate::config::native_field_dimensions(size).unwrap(),
                1000.0,
            )
        };
        assert_eq!(preset(25), [2496, 1872]);
        assert!(validate_gpu_grid_extent(preset(24), stock_limit, stock_buffer).is_ok());
        assert!(validate_gpu_grid_extent(preset(25), stock_limit, stock_buffer).is_err());
        assert!(validate_gpu_grid_extent(preset(12), stock_limit, 8 * 1024).is_err());
    }

    #[test]
    fn native_radius_rounds_double_result_before_chloroplast_blend() {
        // Robots.bas FindRadius numeric boundaries, evaluated with Single PI.
        for (body, chloroplasts, bits) in [
            (1.0, 0.0, 0x3f80_0000),
            (1.0, 16_000.0, 0x434f_8000),
            (1.0, 32_000.0, 0x43cf_8000),
            (1_000.0, 0.0, 0x42e4_8ebe),
            (153.94616, 0.0, 0x425c_80e6),
            (1_000.0, 12_345.0, 0x4366_4a98),
        ] {
            assert_eq!(organism_radius(body, chloroplasts, false).to_bits(), bits);
        }
        assert_eq!(organism_radius(1.0, 16_000.0, true), 60.0);
    }

    #[test]
    fn native_radius_rounds_chloroplast_blend_once_at_the_second_assignment() {
        let body = f32::from_bits(0x4517_efef);
        let chloroplasts = f32::from_bits(0x46e4_b4a6);
        assert_eq!(
            native_organism_radius(body, chloroplasts, false).to_bits(),
            0x43c4_a39f
        );
        assert_eq!(
            organism_radius(body, chloroplasts, false).to_bits(),
            0x43c4_a3a0
        );
    }
}
