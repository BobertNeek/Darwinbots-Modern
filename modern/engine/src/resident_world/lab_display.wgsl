// A read-only presentation pass, not a simulation stage. Both input buffers
// refer to the already committed banks. Only the bounded output is written.
@group(0) @binding(0) var<storage,read> control: array<u32>;
@group(0) @binding(1) var<storage,read> flights: array<u32>;
@group(0) @binding(2) var<storage,read_write> painted: array<atomic<u32>>;

@compute @workgroup_size(64)
fn project_flights(@builtin(global_invocation_id) index: vec3u) {
    let rows=arrayLength(&flights)/24u;
    if index.x>=rows {return;}
    let at=(rows*control[0]+index.x)*12u;
    let phase=flights[at+4u];
    if phase==0u || phase==3u || phase>6u {return;}
    let next=atomicAdd(&painted[0],1u);
    if next>=(arrayLength(&painted)-1u)/7u {return;}
    let slot=1u+next*7u;
    atomicStore(&painted[slot],phase);
    atomicStore(&painted[slot+1u],flights[at+6u]);
    atomicStore(&painted[slot+2u],flights[at+7u]);
    atomicStore(&painted[slot+3u],flights[at]);
    atomicStore(&painted[slot+4u],flights[at+1u]);
    atomicStore(&painted[slot+5u],flights[at+2u]);
    atomicStore(&painted[slot+6u],flights[at+3u]);
}
