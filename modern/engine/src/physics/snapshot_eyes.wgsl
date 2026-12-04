// One workgroup per observer. Lanes walk contiguous stripes of occupied grid
// rows, compute angular overlap for all nine eyes, then reduce deterministically.
struct Eye { center: f32, half_width: f32, reach: f32 }
struct Row { hits: array<u32, 9> }
@group(0) @binding(0) var<storage, read> bodies: array<vec4<f32>>;
@group(0) @binding(1) var<storage, read> eyes: array<Eye>;
@group(0) @binding(2) var<storage, read> grid: array<u32>;
@group(0) @binding(3) var<storage, read_write> result: array<Row>;
var<workgroup> wins: array<atomic<u32>, 9>;

@compute @workgroup_size(32)
fn main(@builtin(workgroup_id) group: vec3<u32>, @builtin(local_invocation_index) lane: u32) {
    let me = group.x;
    let a = bodies[me];
    if (lane < 9u) { atomicStore(&wins[lane], 0u); }
    workgroupBarrier();
    if (a.w >= 0.0) {
        let origin = vec2<i32>(bitcast<i32>(grid[0]), bitcast<i32>(grid[1]));
        let dims = vec2<i32>(i32(grid[2]), i32(grid[3]));
        let reach = a.w + a.z + bitcast<f32>(grid[4]);
        let cell_size = bitcast<f32>(grid[5]);
        let lo = max(vec2<i32>(0), vec2<i32>(floor((a.xy - reach) / cell_size)) - origin);
        let hi = min(dims - 1, vec2<i32>(floor((a.xy + reach) / cell_size)) - origin);
        var local_best: array<u32, 9>;
        for (var y = lo.y; y <= hi.y; y++) {
            let start = grid[6 + y * dims.x + lo.x];
            let end = grid[6 + y * dims.x + hi.x + 1];
            for (var entry = start + lane; entry < end; entry += 32u) {
                let other = grid[entry];
                if (other == me) { continue; }
                let b = bodies[other];
                let d = b.xy - a.xy;
                let center2 = dot(d, d);
                let outer = a.w + a.z + b.z;
                if (center2 > outer * outer) { continue; }
                let center = sqrt(center2);
                let edge = max(0.0, center - a.z - b.z);
                var angle = 0.0;
                var spread = 3.141592654;
                if (center > 0.0) {
                    angle = atan2(-d.y, d.x);
                    spread = atan(b.z / center);
                }
                if (angle < 0.0) { angle += 6.283185307; }
                for (var i = 0u; i < 9u; i++) {
                    let eye = eyes[me * 9u + i];
                    let diff = abs(angle - eye.center);
                    if (edge > eye.reach || min(diff, 6.283185307 - diff) > eye.half_width + spread) { continue; }
                    let ratio = eye.reach / (edge + 10.0);
                    let value = u32(round(min(32000.0, select(ratio * ratio, 32000.0, edge == 0.0))));
                    if (value != 0u) {
                        // Highest word wins; equal strengths prefer the lower slot.
                        local_best[i] = max(local_best[i], (value << 16u) | (65535u - other));
                    }
                }
            }
        }
        for (var i = 0u; i < 9u; i++) {
            if (local_best[i] != 0u) { atomicMax(&wins[i], local_best[i]); }
        }
    }
    workgroupBarrier();
    if (lane < 9u) { result[me].hits[lane] = atomicLoad(&wins[lane]); }
}
