// One workgroup per observer. Lanes walk contiguous stripes of occupied grid
// rows, compute angular overlap for all nine eyes, then reduce deterministically.
struct Eye { center: f32, half_width: f32, reach: f32 }
struct Row { hits: array<u32, 9> }
@group(0) @binding(0) var<storage, read> bodies: array<vec4<f32>>;
@group(0) @binding(1) var<storage, read> eye_words: array<u32>;
@group(0) @binding(2) var<storage, read> grid: array<u32>;
@group(0) @binding(3) var<storage, read_write> result: array<Row>;
var<workgroup> eyes: array<Eye, 9>;
var<workgroup> wins: array<atomic<u32>, 9>;

const PI = 3.141592654;
const TAU = 6.283185307;

// CPU reference: vision.rs. The signed 12-bit fields are the native direction
// and width remainders; high bit of the first eye records the raw width sum.
fn unpack_cone(word: u32, i: u32, heading: f32, daylight: f32) -> Eye {
    let dir = extractBits(bitcast<i32>(word), 0u, 12u);
    let width = extractBits(bitcast<i32>(word), 12u, 12u);
    let bearing = heading + f32(dir) / 200.0 + (4.0 - f32(i)) * PI / 18.0;
    let center = bearing - floor(bearing / TAU) * TAU;
    var absolute = width + 35;
    if (absolute <= 0) { absolute += 1256; }
    var reach = 1440.0;
    if (absolute != 35) {
        reach = max(0.0, 1440.0 * (1.0 - log(f32(absolute) / 35.0) * 0.25));
    }
    var half_width = f32(width) / 400.0;
    if (half_width > PI - PI / 36.0) { half_width -= PI; }
    if (half_width < -PI / 36.0) { half_width += PI; }
    return Eye(center, half_width + PI / 36.0, reach * daylight);
}

@compute @workgroup_size(32)
fn main(@builtin(workgroup_id) group: vec3<u32>, @builtin(local_invocation_index) lane: u32) {
    let me = group.x;
    let a = bodies[me];
    let heading = bitcast<f32>(eye_words[me * 10u]);
    let custom = (eye_words[me * 10u + 1u] & (1u << 30u)) != 0u;
    if (lane < 9u) {
        atomicStore(&wins[lane], 0u);
        if (custom) {
            eyes[lane] = unpack_cone(eye_words[me * 10u + lane + 1u], lane, heading, max(a.w, 0.0));
        }
    }
    workgroupBarrier();
    if (a.w >= 0.0) {
        let origin = vec2<i32>(bitcast<i32>(grid[0]), bitcast<i32>(grid[1]));
        let dims = vec2<i32>(i32(grid[2]), i32(grid[3]));
        var target_range = 1440.0 * a.w;
        if (custom && (eye_words[me * 10u + 1u] >> 31u) != 0u) {
            target_range = 0.0;
            for (var i = 0u; i < 9u; i++) { target_range = max(target_range, eyes[i].reach); }
        }
        let reach = target_range + a.z + bitcast<f32>(grid[4]);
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
                let outer = target_range + a.z + b.z;
                if (center2 > outer * outer) { continue; }
                let center = sqrt(center2);
                let edge = max(0.0, center - a.z - b.z);
                if (edge > target_range) { continue; }
                var angle = 0.0;
                var spread = 3.141592654;
                if (center > 0.0) {
                    angle = atan2(-d.y, d.x);
                    spread = atan(b.z / center);
                }
                if (!custom) {
                    // Default eyes are contiguous equal-width sectors. Project the
                    // angular interval to an index interval: only affected bins
                    // need a max operation and every hit shares one strength.
                    var lo_eye = 0;
                    var hi_eye = 8;
                    if (center > 0.0) {
                        let phase = angle - heading;
                        let relative = phase - TAU * floor((phase + PI) / TAU);
                        let idx = 4.0 - relative * (18.0 / PI);
                        let half_span = 0.5 + spread * (18.0 / PI);
                        lo_eye = max(0, i32(ceil(idx - half_span)));
                        hi_eye = min(8, i32(floor(idx + half_span)));
                    }
                    let ratio = target_range / (edge + 10.0);
                    let value = u32(round(min(32000.0, select(ratio * ratio, 32000.0, edge == 0.0))));
                    if (value > 0u) {
                        let key = (value << 16u) | (65535u - other);
                        for (var i = lo_eye; i <= hi_eye; i++) { local_best[i] = max(local_best[i], key); }
                    }
                    continue;
                }
                if (angle < 0.0) { angle += TAU; }
                for (var i = 0u; i < 9u; i++) {
                    let eye = eyes[i];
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
