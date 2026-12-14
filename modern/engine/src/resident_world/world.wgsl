// Bulk-synchronous opt-in world. Current bank is never written by a stage.
// An error preserves current bank, tick and cumulative counters.
struct Config {
    size: vec2f,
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
    cell_dimensions: vec2u,
    geometry: u32,
    words_per_cell: u32,
    bitset_words: u32,
    native_photosynthesis: u32,
    sun_band: vec2f,
    day_ticks: u32,
    dark_ticks: u32,
    fine_dimensions: vec2u,
    fine_buckets: u32,
    native_phase_options: u32,
    native_units_per_device: f32,
    max_contact_diameter: f32,
    ambient_impulse: f32,
    plant_body_permille: u32,
    schedule: vec4u,
    transport: vec4u,
    env_counts: vec4u,
    obstacles: array<vec4f, 16>,
    biomes_geo: array<vec4f, 16>,
    biomes_param: array<vec4f, 16>,
    teleporters_src: array<vec4f, 16>,
    teleporters_dst: array<vec4f, 16>,
}

struct Body {
    position: vec2f,
    velocity: vec2f,
    energy: i32,
    food: i32,
    heading: f32,
    allele_delta: i32,
    generation: u32,
    genome: u32,
    alive: u32,
    mutations: u32,
    chloroplasts: i32,
    slime_tenths: i32,
    waste: i32,
    age: u32,
    radius: f32,
    radius_pad: u32,
}

struct Proposal {
    force: vec2f,
    aim: i32,
    shoot: i32,
    reproduction: i32,
    prey: u32,
    prey_generation: u32,
    accepted: i32,
    ready: u32,
    make_chloroplasts: i32,
    make_slime: i32,
    p2: u32,
    contact_shift: vec2f,
}

@group(0) @binding(0) var<storage,read_write> bodies: array<Body>;
@group(0) @binding(1) var<storage,read_write> control: array<atomic<u32>>;
@group(0) @binding(2) var<storage,read_write> dna: array<i32>;
@group(0) @binding(3) var<storage,read_write> proposal: array<Proposal>;
@group(0) @binding(4) var<storage,read_write> donors: array<atomic<i32>>;
@group(0) @binding(5) var<storage,read_write> vacancies: array<atomic<u32>>;
@group(0) @binding(6) var<uniform> cfg: Config;
@group(0) @binding(7) var<storage,read_write> cells: array<atomic<u32>>;
@group(0) @binding(8) var<storage,read_write> fine: array<atomic<u32>>;

const NONE: u32 = 0xffffffffu;
const HEAD: u32 = 0u;
const TICK: u32 = 1u;
const ERROR: u32 = 2u;
const SCRATCH: u32 = 32u;
const FLIGHT_DIAG: u32 = 19u;
const FLIGHT_TALLY_LEN: u32 = 7u;
const COUNT: u32 = 13u;
const CHLOROPLAST_MATTER: u32 = 26u;
const CHLOROPLAST_SCRATCH: u32 = SCRATCH+COUNT+3u+FLIGHT_TALLY_LEN;
const NATIVE_COVER_SCRATCH: u32 = CHLOROPLAST_SCRATCH+1u;
const ACTUATION_TOTAL: u32 = 27u;
const ACTUATION_SCRATCH: u32 = NATIVE_COVER_SCRATCH+1u;
const ACTUATION_FIELDS: u32 = 5u;
const ACTUATION_PHASE: u32 = 3u;
const COVER_SCALE: f32 = 1048576.;
const MATERIAL_SCALE: i32 = 32768;
var<workgroup> plant_area_parts: array<u32,64>;
const CELL_LIMIT: i32 = 1000000;
const TAU: f32 = 6.283185307;
const FLIGHT_WORDS: u32 = 12u;
fn traveling()->bool {return cfg.transport.x!=0u;}
fn flight_count()->u32 {return cfg.transport.z;}
fn ledger_offset()->u32 {return 2u*flight_count()*FLIGHT_WORDS;}
const PRIVATE_WORDS:u32=64u;
fn private_mode()->bool {return (cfg.native_phase_options&16u)!=0u;}
fn peer_mode()->bool {return (cfg.native_phase_options&32u)!=0u;}
fn actuation_mode()->bool {return (cfg.native_phase_options&64u)!=0u;}
fn virtual_mode()->bool {return (cfg.native_phase_options&128u)!=0u;}
fn mutable_dna_mode()->bool {return (cfg.native_phase_options&256u)!=0u;}
const MUTABLE_DNA_MAX_BLOCKS:u32=192u;
const MUTABLE_DNA_STRIDE:u32=386u;
const EXT_STRIDE:u32=40u;
const SCENT_COUNT:u32=32u;
const SCENT_WORDS:u32=4u;
const MAILBOX_WORDS:u32=8u;
const VIRUS_PHASE:u32=4u;
const VENOM_PHASE:u32=5u;
const POISON_PHASE:u32=6u;
const PI:f32=3.141592654;

fn slot_dna_base(bank:u32,id:u32)->u32 {
    return (arrayLength(&dna)-2u*cfg.capacity*MUTABLE_DNA_STRIDE)+(bank*cfg.capacity+id)*MUTABLE_DNA_STRIDE;
}
fn slot_ext_base(bank:u32,id:u32)->u32 {
    return (arrayLength(&dna)-2u*cfg.capacity*(MUTABLE_DNA_STRIDE+EXT_STRIDE))+(bank*cfg.capacity+id)*EXT_STRIDE;
}
fn scent_base(bank:u32)->u32 {
    return arrayLength(&dna)-2u*cfg.capacity*(MUTABLE_DNA_STRIDE+EXT_STRIDE)-2u*SCENT_COUNT*SCENT_WORDS+bank*SCENT_COUNT*SCENT_WORDS;
}
fn mailbox_offset(id:u32)->u32 {
    return ledger_offset()+2u*cfg.capacity+id*MAILBOX_WORDS;
}
fn scent_cursor_offset()->u32 {
    return ledger_offset()+2u*cfg.capacity+cfg.capacity*MAILBOX_WORDS;
}
fn clear_slot_ext(bank:u32,id:u32) {
    let dst=slot_ext_base(bank,id);
    for(var k=0u;k<EXT_STRIDE;k+=1u) {dna[dst+k]=0;}
    dna[dst+5u]=-1;  // tie_partner = none
    dna[dst+26u]=-1; // disguise_genome = none
}
fn add_mailbox_impulse(target_id:u32,impulse:vec2f) {
    if target_id>=cfg.capacity {return;}
    let mb=mailbox_offset(target_id);
    let qx=i32(clamp(round(impulse.x*4096.),-100000.,100000.));
    let qy=i32(clamp(round(impulse.y*4096.),-100000.,100000.));
    if qx!=0 {atomicAdd(&fine[mb+4u],bitcast<u32>(qx));}
    if qy!=0 {atomicAdd(&fine[mb+5u],bitcast<u32>(qy));}
}
fn emit_gpu_scent(dst_bank:u32,pos:vec2f,kind:i32) {
    let idx=atomicAdd(&fine[scent_cursor_offset()],1u)%SCENT_COUNT;
    let at=scent_base(dst_bank)+idx*SCENT_WORDS;
    dna[at]=bitcast<i32>(pos.x);
    dna[at+1u]=bitcast<i32>(pos.y);
    dna[at+2u]=clamp(kind,1,3);
    dna[at+3u]=bitcast<i32>(1.0);
}
fn splice_gene_from_slot(src_bank:u32,donor_id:u32,dst_bank:u32,target_id:u32,gene_1based:u32)->bool {
    if donor_id>=cfg.capacity || target_id>=cfg.capacity || donor_id==target_id {return false;}
    let src=slot_dna_base(src_bank,donor_id);
    let dst=slot_dna_base(dst_bank,target_id);
    let dn=min(u32(max(dna[src],0)),MUTABLE_DNA_MAX_BLOCKS);
    let tn=min(u32(max(dna[dst],0)),MUTABLE_DNA_MAX_BLOCKS);
    if dn<2u || tn==0u {return false;}
    // Locate the requested 1-based gene (fallback to first gene if out of range).
    var gene_idx=0u;
    var start_pc=0u;
    var end_pc=0u;
    var found=false;
    var first_start=0u;
    var first_end=0u;
    var has_first=false;
    var in_gene=false;
    var cur_start=0u;
    for(var pc=0u;pc<dn;pc+=1u) {
        let op=dna[src+2u+pc*2u];
        if op==3 || (op==4 && !in_gene) {
            gene_idx+=1u;
            cur_start=pc;
            in_gene=true;
        } else if op==5 && in_gene {
            if !has_first {
                first_start=cur_start;
                first_end=pc;
                has_first=true;
            }
            if gene_idx==max(1u,gene_1based) {
                start_pc=cur_start;
                end_pc=pc;
                found=true;
                break;
            }
            in_gene=false;
        }
    }
    if !found {
        if !has_first {return false;}
        start_pc=first_start;
        end_pc=first_end;
    }
    let glen=end_pc-start_pc+1u;
    var ins=tn;
    if tn>0u && dna[dst+2u+(tn-1u)*2u]==6 {ins=tn-1u;}
    if ins+glen+1u>MUTABLE_DNA_MAX_BLOCKS {return false;}
    for(var k=0u;k<glen;k+=1u) {
        dna[dst+2u+(ins+k)*2u]=dna[src+2u+(start_pc+k)*2u];
        dna[dst+2u+(ins+k)*2u+1u]=dna[src+2u+(start_pc+k)*2u+1u];
    }
    dna[dst+2u+(ins+glen)*2u]=6;
    dna[dst+2u+(ins+glen)*2u+1u]=0;
    dna[dst]=i32(ins+glen+1u);
    return true;
}
fn copy_slot_dna(src_bank:u32,src_id:u32,dst_bank:u32,dst_id:u32) {
    let src=slot_dna_base(src_bank,src_id);
    let dst=slot_dna_base(dst_bank,dst_id);
    let n=min(u32(max(dna[src],0)),MUTABLE_DNA_MAX_BLOCKS);
    dna[dst]=i32(n);
    dna[dst+1u]=dna[src+1u];
    for(var k=0u;k<n*2u;k+=1u) {
        dna[dst+2u+k]=dna[src+2u+k];
    }
}
fn mutate_slot_dna(dst_bank:u32,child_id:u32,child_gen:u32)->bool {
    let dst=slot_dna_base(dst_bank,child_id);
    let n=min(u32(max(dna[dst],0)),MUTABLE_DNA_MAX_BLOCKS);
    if n==0u {return false;}
    for(var attempt=0u;attempt<6u;attempt+=1u) {
        let pc=random(child_id,child_gen,0xc8013ea4u,attempt*4u)%n;
        let idx=dst+2u+pc*2u;
        let op=dna[idx];
        let arg=dna[idx+1u];
        // Skip the static address literal immediately preceding a compiled store.
        if op==1 && pc+1u<n && dna[idx+2u]==13 {continue;}
        let r=random(child_id,child_gen,0xc8013ea4u,attempt*4u+1u);
        if op==1 {
            let span=max(1,abs(arg)/6);
            let step=i32(r%u32(min(span,400)))+1;
            let signed_step=select(-step,step,(random(child_id,child_gen,0xc8013ea4u,attempt*4u+2u)&1u)!=0u);
            let next_val=clamp(arg+signed_step,-32000,32000);
            if next_val!=arg {
                dna[idx+1u]=next_val;
                return true;
            }
        } else if op==9 || op==10 || op==11 || op==14 {
            let comps=array<i32,4>(9,10,11,14);
            let pick=comps[r%4u];
            let next_op=select(pick,comps[(r+1u)%4u],pick==op);
            dna[idx]=next_op;
            return true;
        } else if op==2 {
            let next_sensor=i32(r%15u);
            if next_sensor!=arg {
                dna[idx+1u]=next_sensor;
                return true;
            }
        } else if op==7 || op==15 || op==19 || op==20 {
            let ops=array<i32,4>(7,15,19,20);
            let pick=ops[r%4u];
            dna[idx]=select(pick,ops[(r+1u)%4u],pick==op);
            return true;
        } else if op==13 && (arg>=0 && arg<=2 || arg==7 || arg==8 || arg==13) {
            let acts=array<i32,6>(0,1,2,7,8,13);
            let pick=acts[r%6u];
            dna[idx+1u]=select(pick,acts[(r+1u)%6u],pick==arg);
            return true;
        }
    }
    return false;
}
fn taste_offset(bank:u32,id:u32)->u32 {return actuation_offset(cfg.capacity)+(bank*cfg.capacity+id)*4u;}
fn virtual_offset(id:u32)->u32 {return taste_offset(2u,0u)+65u*id;}
fn clear_taste_row(bank:u32,id:u32) {
    for(var i=0u;i<4u;i+=1u){atomicStore(&fine[taste_offset(bank,id)+i],0u);}
}
fn virtual_tally(kind:u32){atomicAdd(&fine[virtual_offset(cfg.capacity)+kind],1u);}
fn packet_kind(raw:i32)->i32 {
    let address=raw%1000;
    return select(address,-8,address==0);
}
fn virtual_sink(kind:i32)->bool {
    return kind==1 || kind==2 || kind==4 || kind==340 || kind == -8 || (kind>=40 && kind<=99);
}
fn actuation_offset(id:u32)->u32 {return peer_offset(2u,0u)+5u*id;}
fn native_store_word(value:i32)->i32 {
    let rem=value%32000;
    return select(rem,select(-32000,32000,value>0),rem==0 && value!=0);
}
fn actuation_tally(index:u32,value:u32){
    atomicAdd(&control[ACTUATION_SCRATCH+index],value);
}
const PEER_READ:u32=2048u;
const TOUCH_READ:u32=4096u;
fn peer_offset(bank:u32,id:u32)->u32 {
    return private_commands(cfg.capacity)+(bank*cfg.capacity+id)*5u;
}
fn clear_peer_row(n:u32){
    for(var i=0u;i<5u;i+=1u){atomicStore(&fine[n+i],0u);}
}
fn private_offset(bank:u32,id:u32)->u32 {
    return ledger_offset()+2u*cfg.capacity+(bank*cfg.capacity+id)*PRIVATE_WORDS;
}
fn private_commands(id:u32)->u32 {return private_offset(2u,0u)+2u*id;}
fn clear_private(id:u32) {
    if !private_mode() {return;}
    let start=private_offset(1u-atomicLoad(&control[HEAD]),id);
    for(var i=0u;i<PRIVATE_WORDS;i+=1u){atomicStore(&fine[start+i],0u);}
}
fn math_product(a:i32,b:i32)->i32 {
    if a==0||b==0 {return 0;}
    if abs(a)>1000000/abs(b) {return select(-1000000,1000000,(a<0)==(b<0));}
    return a*b;
}

fn source() -> u32 { return atomicLoad(&control[HEAD]) * cfg.capacity; }
fn destination() -> u32 { return cfg.capacity - source(); }
fn failed() -> bool { return atomicLoad(&control[ERROR]) != 0u; }
fn reject(code: u32) { atomicOr(&control[ERROR], code); }
fn count(index:u32, value:u32) {
    if index!=11u || !traveling() {atomicAdd(&control[SCRATCH+index],value);return;}
    // A single pathological mass-removal tick can exceed u32 even if
    // every per-body resource is admitted. Preserve the committed cut.
    var before=atomicLoad(&control[SCRATCH+index]);
    loop {
        if NONE-before<value {reject(8u);return;}
        let changed=atomicCompareExchangeWeak(&control[SCRATCH+index],before,before+value);
        if changed.exchanged {return;}
        before=changed.old_value;
    }
}

fn flight_tally(index:u32,value:u32) {
    atomicAdd(&control[SCRATCH+COUNT+3u+index],value);
}

fn mix32(x0: u32) -> u32 {
    var x = x0;
    x = (x ^ (x >> 16u)) * 0x7feb352du;
    x = (x ^ (x >> 15u)) * 0x846ca68bu;
    return x ^ (x >> 16u);
}
fn random(actor:u32,generation:u32,domain:u32,ordinal:u32)->u32 {
    return mix32(cfg.seed ^ mix32(atomicLoad(&control[TICK])+0x9e3779b9u)
        ^ mix32(actor+0x243f6a88u) ^ mix32(generation+0xb7e15162u)
        ^ mix32(domain) ^ mix32(ordinal+0x85157af5u));
}
fn wrap(p:vec2f)->vec2f { return p - floor(p/cfg.size)*cfg.size; }
fn lit(p:vec2f)->bool {
    let period=cfg.day_ticks+cfg.dark_ticks;
    if period==0u {return true;}
    let daylight=atomicLoad(&control[TICK])%period<cfg.day_ticks;
    let fraction=select(p.y/cfg.size.y,p.x/cfg.size.x,cfg.native_units_per_device>0.);
    return daylight && fraction>=cfg.sun_band.x && fraction<cfg.sun_band.y;
}
fn cell_of(p:vec2f)->vec2u {
    return min(vec2u(p / cfg.size * vec2f(cfg.cell_dimensions)), cfg.cell_dimensions - vec2u(1u));
}
fn flatten(c:vec2u)->u32 { return c.y*cfg.cell_dimensions.x+c.x; }
fn cell_axis_neighbour(center:u32,d:u32,n:u32)->u32 {
    return (center + n + d - 1u) % n;
}
fn native_radius(food:i32, chloroplasts:i32)->f32 {
    // Starter convention: 10 stocked energy units per native body point.
    let body=f32(max(1,food))/10.;
    let body_points=max(body,1.);
    let base=pow(log(body_points)*body_points*216.05636,1./3.);
    let radius=(base+(415.-base)*f32(chloroplasts)/32000.)/cfg.native_units_per_device;
    return clamp(radius,1./cfg.native_units_per_device,cfg.max_contact_diameter*0.5);
}
fn displacement(a:vec2f,b:vec2f)->vec2f {
    let d=b-a;
    return d - round(d/cfg.size)*cfg.size;
}

@compute @workgroup_size(64)
fn begin_tick(@builtin(global_invocation_id) invocation:vec3u) {
    if failed(){return;}
    let id=invocation.x;
    if id==0u && atomicLoad(&control[TICK])==NONE {reject(8u); return;}
    if id<COUNT+3u+FLIGHT_TALLY_LEN {atomicStore(&control[SCRATCH+id],0u);}
    if id==0u {
        atomicStore(&control[CHLOROPLAST_SCRATCH],0u);
        if cfg.native_photosynthesis!=0u {atomicStore(&control[NATIVE_COVER_SCRATCH],0u);}
    }
    if actuation_mode() {
        if id<ACTUATION_FIELDS {atomicStore(&control[ACTUATION_SCRATCH+id],0u);}
        if id<cfg.capacity {
            let packet=actuation_offset(id);
            atomicStore(&fine[packet+3u],0u);
            atomicStore(&fine[packet+4u],0u);
        }
    }
    if virtual_mode(){
        if id<2u {atomicStore(&fine[virtual_offset(cfg.capacity)+id],0u);}
        if id<cfg.capacity {
            clear_taste_row(1u-atomicLoad(&control[HEAD]),id);
            let base=virtual_offset(id);
            for(var i=0u;i<65u;i+=1u){atomicStore(&fine[base+i],0u);}
        }
    }
    if !peer_mode() && id<cfg.bitset_words {atomicStore(&cells[id],0u);}
    if id<2u*cfg.fine_buckets {atomicStore(&fine[id],0u);}
    if traveling() && id<cfg.capacity {
        let ledger=ledger_offset();
        atomicStore(&fine[ledger+id],0u);
        atomicStore(&fine[ledger+cfg.capacity+id],0u);
        if mutable_dna_mode() {
            let mb=mailbox_offset(id);
            for(var k=0u;k<MAILBOX_WORDS;k+=1u) {atomicStore(&fine[mb+k],0u);}
        }
    }
    if mutable_dna_mode() && id<SCENT_COUNT {
        let head=atomicLoad(&control[HEAD]);
        let src_s=scent_base(head)+id*SCENT_WORDS;
        let dst_s=scent_base(1u-head)+id*SCENT_WORDS;
        let kind=dna[src_s+2u];
        let strength=bitcast<f32>(dna[src_s+3u])-0.018;
        if kind>0 && strength>0.04 {
            dna[dst_s]=dna[src_s];
            dna[dst_s+1u]=dna[src_s+1u];
            dna[dst_s+2u]=kind;
            dna[dst_s+3u]=bitcast<i32>(strength);
        } else {
            dna[dst_s]=0;
            dna[dst_s+1u]=0;
            dna[dst_s+2u]=0;
            dna[dst_s+3u]=0;
        }
    }
}

fn fine_cell(p:vec2f)->vec2u {
    return min(vec2u((p/cfg.size)*vec2f(cfg.fine_dimensions)),cfg.fine_dimensions-vec2u(1));
}
fn fine_key(c:vec2u)->u32 {return 1u+c.y*cfg.fine_dimensions.x+c.x;}

fn fine_insert(key:u32)->u32 {
    let mask=cfg.fine_buckets-1u;
    let h=mix32(key)&mask;
    for(var i=0u;i<cfg.fine_buckets;i+=1u) {
        let slot=(h+i)&mask;
        let observed=atomicLoad(&fine[slot]);
        if observed==key {return slot;}
        if observed==0u {
            loop {
                let result=atomicCompareExchangeWeak(&fine[slot],0u,key);
                if result.exchanged || result.old_value==key {return slot;}
                if result.old_value!=0u {break;}
            }
        }
    }
    return NONE;
}

fn fine_lookup(key:u32)->u32 {
    let mask=cfg.fine_buckets-1u;
    let h=mix32(key)&mask;
    for(var i=0u;i<cfg.fine_buckets;i+=1u) {
        let slot=(h+i)&mask;
        let observed=atomicLoad(&fine[slot]);
        if observed==key {return slot;}
        if observed==0u {return NONE;}
    }
    return NONE;
}

@compute @workgroup_size(64)
fn mark_cells(@builtin(global_invocation_id) invocation:vec3u) {
    let id=invocation.x;
    if id>=cfg.capacity || failed(){return;}
    let actor=bodies[source()+id];
    if actor.alive==0u {return;}
    if cfg.geometry==1u {
        let cell=flatten(cell_of(actor.position));
        atomicOr(&cells[cell*cfg.words_per_cell+id/32u],1u<<(id%32u));
    } else {
        let bucket=fine_insert(fine_key(fine_cell(actor.position)));
        if bucket==NONE {reject(16u);return;}
        let previous=atomicExchange(&fine[cfg.fine_buckets+bucket],id+1u);
        // All links are complete before the next dispatch. No CPU upload,
        // per-cell sort, or authoritative queue depends on arrival order.
        atomicStore(&fine[2u*cfg.fine_buckets+id],previous);
    }
    count(COUNT,1u);
}

@compute @workgroup_size(64)
fn clear_peer_index(@builtin(global_invocation_id) invocation:vec3u){
    if !failed() && invocation.x<cfg.bitset_words {atomicStore(&cells[invocation.x],0u);}
}
@compute @workgroup_size(64)
fn mark_peer_index(@builtin(global_invocation_id) invocation:vec3u){
    let id=invocation.x;
    if id>=cfg.capacity || failed(){return;}
    let actor=bodies[destination()+id];
    if actor.alive==0u {return;}
    let cell=flatten(cell_of(actor.position));
    atomicOr(&cells[cell*cfg.words_per_cell+id/32u],1u<<(id%32u));
    count(COUNT,1u);
}

struct Geometry {
    nearest: f32,
    eye: i32,
    peer_eye: i32,
    forward: i32,
    across: i32,
    prey: u32,
    prey_generation: u32,
    optic_demand: u32,
    side_eyes: vec4i,
    repel: vec2f,
    contact_shift: vec2f,
    touch_mask: u32,
    contact_slot: u32,
    contact_generation: u32,
    contact_nearest: f32,
    pack_count: u32,
    disguise_genome: i32,
}

// The verified dry stock rows have no shell. Contributions use one immutable
// old cut and capped native material bounds, never mutate an adjacent actor
// while another invocation reads it.
fn native_slice_mass(b: Body) -> f32 {
    return clamp(f32(b.food)*0.0001 + f32(b.chloroplasts)*0.99,1.,32000.);
}
fn native_pair_contact(a: Body,b: Body,g: ptr<function,Geometry>) {
    // Ordinary native overlaps use raw centers even though their world wraps.
    let span=b.position-a.position;
    let d2=dot(span,span);
    let radius=a.radius+b.radius;
    if d2>=radius*radius || max(abs(span.x),abs(span.y))<0.00001/cfg.native_units_per_device {return;}
    let distance=sqrt(d2);
    let n=span/distance;
    let ma=native_slice_mass(a);
    let mb=native_slice_mass(b);
    let ratio=mb/(ma+mb);
    let immobile=length(a.velocity)<0.0001/cfg.native_units_per_device
        && length(b.velocity)<0.0001/cfg.native_units_per_device;
    // 1/(1+55^0.3): native gradual separation at stock elasticity zero.
    let half=select(0.231084087*ratio,0.5,immobile);
    (*g).contact_shift-=n*((radius-distance)*half);
    let epsilon=0.000001/cfg.native_units_per_device;
    let incoming=max(epsilon,dot(a.velocity,n)*0.99);
    let opposite=min(-epsilon,dot(b.velocity,n)*0.99);
    (*g).repel+=n*((opposite-incoming)*ratio);
}


// Reads from only one frozen body bank, and locally sums the same work for
// both candidate enumerators. Contact influences all peers within 0.9 units,
// not merely the visible nearest struck_actor.
fn native_round_even(x:f32)->f32 {
    let lo=floor(x);
    let fraction=x-lo;
    return lo+select(0.,1.,fraction>0.5||(fraction==0.5&&i32(lo)%2!=0));
}
fn event_direction(actor:Body,event:vec2f,rounded:bool)->u32 {
    // A native touch takes integral event coordinates; shot taste uses the
    // unrounded projectile's previous point in the same basis.
    let scale=cfg.native_units_per_device;
    let source=actor.position*scale;
    let point=event*scale;
    let delta=select(point,vec2f(native_round_even(point.x),native_round_even(point.y)),rounded)-source;
    var angle=0.;
    if delta.x!=0. {
        angle=atan(delta.y/delta.x)-select(0.,3.14,delta.x<0.);
    } else if delta.y!=0. {
        angle=select(-1.57,1.57,delta.y>0.);
    }
    let conventional=-actor.heading-floor(-actor.heading/TAU)*TAU;
    let raw=angle-(6.28-conventional);
    // Equivalent sectors to the native wrap, including strict boundaries.
    let relative=raw-floor(raw/6.28)*6.28;
    if relative>5.49 || relative<0.78 {return 2u;}
    if relative>2.36 && relative<3.92 {return 4u;}
    if relative>0.78 && relative<2.36 {return 8u;}
    if relative>3.92 && relative<5.49 {return 16u;}
    return 0u;
}
fn probe_peer(id:u32,other:u32,actor:Body,peer:Body,heading:vec2f,right:vec2f,
              include_contact:bool,latch_contact:bool,g:ptr<function,Geometry>) {
    if peer.alive==0u {return;}
    let d=displacement(actor.position,peer.position);
    let d2=dot(d,d);
    let native=cfg.native_units_per_device>0.;
    let contact=select(0.9,actor.radius+peer.radius,native);
    if latch_contact && include_contact {
        // Match native's raw (not wrapped) body overlap. The existing's
        // Jacobi physics is unchanged; this records the causally prior contact.
        let raw=peer.position-actor.position;
        let gap2=dot(raw,raw);
        if gap2<contact*contact {
            (*g).touch_mask|=1u|event_direction(actor,peer.position,true);
            if gap2<(*g).contact_nearest || (gap2==(*g).contact_nearest && other<(*g).contact_slot){
                (*g).contact_slot=other;
                (*g).contact_generation=peer.generation;
                (*g).contact_nearest=gap2;
            }
        }
    }
    if include_contact {
        if (cfg.native_phase_options&1u)!=0u {native_pair_contact(actor,peer,g);}
        else if d2<contact*contact {
            if d2>0.000001 {(*g).repel-=d*(0.025*(contact-sqrt(d2))/sqrt(d2));}
            else {(*g).repel.x+=select(-1.,1.,id>other)*0.025*contact;}
        }
    }
    if d2<=0.000001 {return;}
    if mutable_dna_mode() && d2<64.0 && peer.genome==actor.genome {
        (*g).pack_count+=1u;
    }
    let distance=sqrt(d2);
    let gap=select(distance,max(0.,distance-contact),native);
    let metric=select(d2,gap*gap,native);
    let range=select(cfg.sight*0.8,cfg.sight,!native||lit(actor.position));
    // Demand is compiled from real genome reads. Reduce independently
    // over the existing candidate traversal, no extra pass/angle readback.
    if (*g).optic_demand!=0u && metric<range*range {
        let mask=(*g).optic_demand;
        // Native FOV offsets are positive counterclockwise. This world's
        // stored heading uses the opposite sign because screen Y points down.
        let projected=dot(d,heading)*vec4f(0.76604444,0.98480775,0.98480775,0.76604444)
                      +dot(d,right)*vec4f(-0.64278761,-0.17364818,0.17364818,0.64278761);
        let limit=distance*cos(0.08726646+atan(peer.radius/distance));
        let factor=range/(gap+10./cfg.native_units_per_device);
        let light=i32(clamp(round(factor*factor),1.,32000.));
        let present=((vec4u(mask)&vec4u(1u,2u,4u,8u))!=vec4u(0u));
        (*g).side_eyes=max((*g).side_eyes,select(vec4i(0),select(vec4i(0),vec4i(light),projected>=vec4f(limit)),present));
    }
    if metric>=range*range || metric>(*g).nearest ||
        (metric==(*g).nearest && ((*g).prey==NONE || other>=(*g).prey)) {return;}
    let threshold=select(0.64,cos(0.08726646+atan(peer.radius/distance)),native);
    if dot(d,heading)<distance*threshold {return;}
    (*g).prey=other;
    (*g).prey_generation=peer.generation;
    (*g).nearest=metric;
    (*g).disguise_genome=i32(peer.genome);
    if native {
        let factor=range/(gap+10./cfg.native_units_per_device);
        (*g).eye=i32(clamp(round(factor*factor),1.,32000.));
    } else {
        (*g).eye=i32(clamp(127.*(1.-distance/cfg.sight),1.,127.));
    }
    (*g).peer_eye=dna[peer.genome*6u+2u];
    let dv=(peer.velocity-actor.velocity)*select(1.,cfg.native_units_per_device,native);
    (*g).forward=i32(round(dot(dv,heading)));
    (*g).across=i32(round(dot(dv,right)));
}

fn find_geometry(id:u32,base:u32,actor:Body,heading:vec2f,right:vec2f,demand:u32,
                 include_contacts:bool,latch_contact:bool,account:bool)->Geometry {
    var g=Geometry(cfg.sight*cfg.sight,0,0,0,0,NONE,0u,demand,vec4i(0),vec2f(0),vec2f(0),0u,NONE,0u,1e30,0u,-1);
    var visits=0u;
    if cfg.geometry==0u {
        for (var other=0u;other<cfg.capacity;other+=1u) {
            if other==id {continue;}
            visits+=1u;
            probe_peer(id,other,actor,bodies[base+other],heading,right,include_contacts,latch_contact,&g);
        }
    } else if cfg.geometry==1u {
        var cell_count=0u;
        var local_cells:array<u32,9>;
        let center=cell_of(actor.position);
        for (var y=0u; y<min(cfg.cell_dimensions.y,3u); y+=1u) {
            for (var x=0u; x<min(cfg.cell_dimensions.x,3u); x+=1u) {
                local_cells[cell_count]=flatten(vec2u(
                    cell_axis_neighbour(center.x,x,cfg.cell_dimensions.x),
                    cell_axis_neighbour(center.y,y,cfg.cell_dimensions.y)
                ))*cfg.words_per_cell;
                cell_count+=1u;
            }
        }
        // Ascending set bits preserve the original slot order for ties and
        // float addition. No additional sort in geometry or food settlement.
        for (var word=0u;word<cfg.words_per_cell;word+=1u) {
            var available=0u;
            for (var cell=0u;cell<cell_count;cell+=1u) {
                available |= atomicLoad(&cells[local_cells[cell]+word]);
            }
            for (;available!=0u;available&=available-1u) {
                let other=word*32u+firstTrailingBit(available);
                if other==id {continue;}
                visits+=1u;
                probe_peer(id,other,actor,bodies[base+other],heading,right,include_contacts,latch_contact,&g);
            }
        }
    } else {
        let center=fine_cell(actor.position);
        // Mask is a private per-observer set, not a world sort. Restores
        // ascending contact-addition order independent of atomic insert order.
        var local_set:array<u32,128>;
        for (var y=0u;y<min(cfg.fine_dimensions.y,3u);y+=1u) {
            for (var x=0u;x<min(cfg.fine_dimensions.x,3u);x+=1u) {
                let near=vec2u(
                    cell_axis_neighbour(center.x,x,cfg.fine_dimensions.x),
                    cell_axis_neighbour(center.y,y,cfg.fine_dimensions.y));
                let bucket=fine_lookup(fine_key(near));
                if bucket==NONE {continue;}
                let first=atomicLoad(&fine[cfg.fine_buckets+bucket]);
                for(var link=first;link!=0u;link=atomicLoad(&fine[2u*cfg.fine_buckets+link-1u])) {
                    let other=link-1u;
                    if other==id {continue;}
                    local_set[other/32u]|=1u<<(other%32u);
                }
            }
        }
        for (var word=0u;word<cfg.words_per_cell;word+=1u) {
            for(var available=local_set[word];available!=0u;available&=available-1u) {
                let other=word*32u+firstTrailingBit(available);
                visits+=1u;
                probe_peer(id,other,actor,bodies[base+other],heading,right,include_contacts,latch_contact,&g);
            }
        }
        // A contact-sized cell covers at least 0.9 identity units. Any
        // unvisited center must lie beyond one side of this 3×3 box.
        // If an axis has <=3 cells its whole ring was visited on that axis.
        let size=cfg.size/vec2f(cfg.fine_dimensions);
        let lo=vec2f(center)*size;
        let axis_bound=size+min(actor.position-lo,lo+size-actor.position);
        let bound=select(axis_bound,vec2f(cfg.sight+1.0),cfg.fine_dimensions<=vec2u(3u));
        let epsilon=max(0.001,max(cfg.size.x,cfg.size.y)*0.000002);
        let clearance=max(0.0,min(bound.x,bound.y)-epsilon);
        if clearance>=cfg.sight || (g.prey!=NONE && g.nearest<clearance*clearance) {
            if account {count(COUNT+2u,1u);}
        } else {
            for(var other=0u;other<cfg.capacity;other+=1u) {
                if other==id || (local_set[other/32u]&(1u<<(other%32u)))!=0u {continue;}
                visits+=1u;
                probe_peer(id,other,actor,bodies[base+other],heading,right,false,false,&g);
            }
        }
    }
    if account {count(COUNT+1u,visits);}
    return g;
}

@compute @workgroup_size(64)
fn sense_compute(@builtin(global_invocation_id) invocation:vec3u) {
    let id=invocation.x;
    if id>=cfg.capacity || failed(){return;}
    let base = source();
    let actor=bodies[base+id];
    var a=Proposal(vec2f(0),0,0,0,NONE,0u,0,0u,0,0,0u,vec2f(0));
    atomicStore(&donors[id],select(actor.food,actor.energy,traveling()));
    if actor.alive==0u {proposal[id]=a;return;}
    if actor.genome>=cfg.program_count {reject(1u);return;}
    let local=actor.genome*6u;
    let heading=vec2f(cos(actor.heading),sin(actor.heading));
    let right=vec2f(-heading.y,heading.x);
    let fixed_ports=(cfg.native_phase_options&8u)!=0u;
    let capabilities=select(0u,u32(dna[local+4u]),fixed_ports);
    let owns_memory=private_mode() && ((capabilities&256u)!=0u || virtual_mode());
    let old_mem=private_offset(atomicLoad(&control[HEAD]),id);
    let candidate_mem=private_offset(1u-atomicLoad(&control[HEAD]),id);
    if owns_memory {
        // Owner is the only possible accessor. Publish by the same commit
        // bit as physics and packets, not by a separate mutable host mirror.
        for(var i=0u;i<60u;i+=1u){atomicStore(&fine[candidate_mem+i],atomicLoad(&fine[old_mem+i]));}
    }
    let demand=select(capabilities&15u,15u,mutable_dna_mode());
    let peer=peer_mode();
    let read_peer=(capabilities&PEER_READ)!=0u;
    let read_touch=(capabilities&TOUCH_READ)!=0u;
    let g=find_geometry(id,base,actor,heading,right,demand,true,peer&&(read_peer||read_touch),true);
    let next_port=peer_offset(1u-atomicLoad(&control[HEAD]),id);
    let old_port=peer_offset(atomicLoad(&control[HEAD]),id);
    var outgoing=0;
    var incoming=0;
    var touch=0u;
    if peer {
        outgoing=bitcast<i32>(atomicLoad(&fine[old_port]));
        incoming=bitcast<i32>(atomicLoad(&fine[old_port+1u]));
        touch=atomicLoad(&fine[old_port+2u]);
        atomicStore(&fine[next_port+2u],select(0u,g.touch_mask,read_touch));
        atomicStore(&fine[next_port+3u],select(0u,g.contact_slot+1u,read_peer&&g.contact_slot!=NONE));
        atomicStore(&fine[next_port+4u],select(0u,g.contact_generation,read_peer&&g.contact_slot!=NONE));
    }
    let unpublished=cfg.schedule.w!=0u && actor.age==0u;
    a.prey=select(g.prey,NONE,unpublished);
    a.prey_generation=select(g.prey_generation,0u,unpublished);
    if a.prey!=NONE {count(1u,1u);}
    let peripheral=select(g.side_eyes,vec4i(0),unpublished);
    let mutable_dna=mutable_dna_mode();
    let head_bank=atomicLoad(&control[HEAD]);
    let dst_bank=1u-head_bank;
    let dna_row=select(0u,slot_dna_base(head_bank,id),mutable_dna);
    let my_eye=select(dna[local+2u],dna[dna_row+1u],mutable_dna);
    let ext_src=select(0u,slot_ext_base(head_bank,id),mutable_dna);
    let ext_dst=select(0u,slot_ext_base(dst_bank,id),mutable_dna);

    var cur_shell=0;
    var cur_venom=0;
    var cur_poison=0;
    var cur_paralyzed=0;
    var cur_poisoned=0;
    var cur_tie_partner=-1;
    var cur_tie_partner_gen=0;
    var cur_tie_port=0;
    var cur_tie_rest_len=200;
    var cur_tie_age=0;
    var cur_virus_timer=0;
    var cur_virus_gene=0;
    var flag_count=0;
    var flag_angle=0;
    var flag_spread=0;
    var flag_beat=0;
    var p_hairs=0;
    var p_hair_pull=0;
    var p_steal_sun=0;
    var p_sleep=0;
    var p_arm=0;
    var p_arm_dir=0;
    var p_nest_glue=0;
    var p_bubbles=0;
    var p_glow=0;
    var p_disguise=0;
    var p_disguise_genome=-1;
    var p_flags_packed=0;
    var smell_food=0;
    var smell_danger=0;
    var smell_turn=0;
    let pack_count=i32(min(g.pack_count,32000u));

    if mutable_dna {
        cur_shell=dna[ext_src+0u];
        cur_venom=dna[ext_src+1u];
        cur_poison=dna[ext_src+2u];
        cur_paralyzed=dna[ext_src+3u];
        cur_poisoned=dna[ext_src+4u];
        cur_tie_partner=dna[ext_src+5u];
        cur_tie_partner_gen=dna[ext_src+6u];
        cur_tie_port=dna[ext_src+7u];
        cur_tie_rest_len=dna[ext_src+8u];
        cur_tie_age=dna[ext_src+9u];
        cur_virus_timer=dna[ext_src+10u];
        cur_virus_gene=dna[ext_src+11u];
        flag_count=dna[ext_src+12u];
        flag_angle=dna[ext_src+13u];
        flag_spread=dna[ext_src+14u];
        flag_beat=dna[ext_src+15u];
        p_hairs=dna[ext_src+16u];
        p_hair_pull=dna[ext_src+17u];
        p_steal_sun=dna[ext_src+18u];
        p_sleep=dna[ext_src+19u];
        p_arm=dna[ext_src+20u];
        p_arm_dir=dna[ext_src+21u];
        p_nest_glue=dna[ext_src+22u];
        p_bubbles=dna[ext_src+23u];
        p_glow=dna[ext_src+24u];
        p_disguise=dna[ext_src+25u];
        p_disguise_genome=dna[ext_src+26u];
        p_flags_packed=dna[ext_src+31u];

        // Sample drifting GPU chemical scent puffs (Food=1, Danger=2, Home=3).
        var food_tot=0.0;
        var danger_tot=0.0;
        var steer_bias=0.0;
        let sb=scent_base(head_bank);
        for(var si=0u;si<SCENT_COUNT;si+=1u) {
            let at=sb+si*SCENT_WORDS;
            let skind=dna[at+2u];
            if skind==0 {continue;}
            let sp=vec2f(bitcast<f32>(dna[at]),bitcast<f32>(dna[at+1u]));
            let sstr=bitcast<f32>(dna[at+3u]);
            let sd=displacement(actor.position,sp);
            let sd2=dot(sd,sd);
            if sd2>38.44 || sd2<0.0004 {continue;}
            let sdist=sqrt(sd2);
            let w=sstr*(1.0-sdist/6.2);
            let side_val=clamp(dot(sd,right)/sdist,-1.0,1.0);
            if skind==1 {
                food_tot+=w;
                steer_bias-=side_val*w*120.0;
            } else if skind==2 {
                danger_tot+=w;
                steer_bias+=side_val*w*140.0;
            }
        }
        smell_food=i32(clamp(food_tot*250.0,0.0,1000.0));
        smell_danger=i32(clamp(danger_tot*250.0,0.0,1000.0));
        smell_turn=i32(clamp(steer_bias,-100.0,100.0));
    }

    let sensed=array<i32,33>(
        select(g.eye,0,unpublished),select(g.peer_eye,0,unpublished),my_eye,
        select(g.forward,0,unpublished),select(g.across,0,unpublished),actor.energy,
        actor.chloroplasts,select(0,32000,!unpublished&&lit(actor.position)),actor.waste,
        i32(min(actor.age,32000u)),
        peripheral.x,peripheral.y,peripheral.z,peripheral.w,
        actor.food/10,
        cur_shell,cur_venom,cur_poison,cur_paralyzed,cur_poisoned,
        select(0,1,cur_tie_partner>=0),select(0,cur_tie_port,cur_tie_partner>=0),select(0,1,cur_tie_partner>=0 && cur_tie_age>=20),
        cur_virus_timer,
        flag_count,smell_food,smell_danger,smell_turn,pack_count,p_sleep,p_hairs,p_bubbles,p_glow
    );
    var istack:array<i32,16>;
    var bstack:array<bool,16>;
    var ints=0u;
    var bools=0u;
    var running=false;
    var execute_block=false;
    var up=0;
    var side=0;
    var left_thrust=0;
    var down=0;
    var turn_left=0;
    var store_body=0;
    var feed_body=0;
    var shoot_val=0;
    var req_make_shell=0;
    var req_make_venom=0;
    var req_make_poison=0;
    var req_tie_port=0;
    var req_tielen=0;
    var req_sharenrg=0;
    var req_mkvirus_gene=0;
    var req_vshoot_power=0;
    var req_drop_scent=0;
    var req_harpoon=0;
    var req_harpoon_dir=0;
    var req_share_gene=0;

    let program_base=select(u32(dna[local]),dna_row+2u,mutable_dna);
    let blocks=select(u32(dna[local+1u]),min(u32(max(dna[dna_row],0)),MUTABLE_DNA_MAX_BLOCKS),mutable_dna);
    for (var pc=0u;pc<blocks;pc+=1u) {
        let op=dna[program_base+pc*2u];
        var arg=dna[program_base+pc*2u+1u];
        if !mutable_dna && i32(pc)==dna[local+3u] {arg+=actor.allele_delta;}
        // The loader admits only this bounded, nonnested native subset.
        if op==3 {ints=0u;bools=0u;running=false;execute_block=true;continue;}
        if op==4 {
            var permit=true;
            for (var j=0u;j<bools;j+=1u) {permit=permit && bstack[j];}
            ints=0u;bools=0u;running=true;execute_block=permit;continue;
        }
        if op==30 {ints=0u;bools=0u;running=true;execute_block=!execute_block;continue;}
        if op==5 {ints=0u;bools=0u;running=false;execute_block=false;continue;}
        if op==6 {break;}
        if !execute_block {continue;}
        switch op {
            case 1:{if ints<16u {istack[ints]=arg;ints+=1u;}}
            case 2:{if ints<16u {istack[ints]=sensed[min(u32(max(arg,0)),32u)];ints+=1u;}}
            case 7:{if ints>=2u {ints-=1u;istack[ints-1u]=clamp(istack[ints-1u]+istack[ints],-1000000,1000000);}}
            case 8:{if ints>=1u {let bound=abs(istack[ints-1u]);istack[ints-1u]=i32(random(id,actor.generation,0xd1b54a35u,pc)%u32(bound+1));}}
            case 9,10,11,14:{
                if ints>=2u && bools<16u {
                    ints-=2u;let lhs=istack[ints];let rhs=istack[ints+1u];
                    bstack[bools]=select(select(select(lhs!=rhs,lhs==rhs,op==10),lhs>rhs,op==9),lhs<rhs,op==14);
                    bools+=1u;
                }
            }
            case 15:{
                if ints>=2u {
                    ints-=1u;
                    let divisor=istack[ints];
                    if divisor==0 {istack[ints-1u]=0;}
                    else {istack[ints-1u]/=divisor;}
                }
            }
            case 12:{if bools>=2u {bools-=1u;bstack[bools-1u]=bstack[bools-1u]||bstack[bools];}}
            case 16:{
                if !owns_memory || arg<40 || arg>99 {reject(1u); return;}
                istack[ints]=bitcast<i32>(atomicLoad(&fine[candidate_mem+u32(arg-40)]));
                ints+=1u;
            }
            case 17:{
                ints-=2u;
                let address=istack[ints+1u];
                if !owns_memory || address<40 || address>99 {reject(1u);return;}
                atomicStore(&fine[candidate_mem+u32(address-40)],bitcast<u32>(clamp(istack[ints],-32000,32000)));
            }
            case 18:{
                ints-=1u;
                let address=istack[ints];
                if !owns_memory || address<40 || address>99 {reject(1u);return;}
                let lane=candidate_mem+u32(address-40);
                let old=bitcast<i32>(atomicLoad(&fine[lane]));
                atomicStore(&fine[lane],bitcast<u32>(clamp(old+arg,-32000,32000)));
            }
            case 19:{if ints>=2u {ints-=1u;istack[ints-1u]=clamp(istack[ints-1u]-istack[ints],-1000000,1000000);}}
            case 20:{if ints>=2u {ints-=1u;istack[ints-1u]=math_product(istack[ints-1u],istack[ints]);}}
            case 24:{
                var value=0;
                switch arg {
                    case 1:{value=up;}
                    case 2:{value=down;}
                    case 4:{value=side;}
                    case 5:{value=a.aim;}
                    case 6:{value=turn_left;}
                    default:{reject(1u);return;}
                }
                istack[ints]=value;
                ints+=1u;
            }
            case 26:{
                if !peer {reject(1u);return;}
                var value=0;
                if arg==0 {value=incoming;}
                else if arg==6 {value=outgoing;}
                else if arg>=7 {
                    if !virtual_mode() || arg>10 {reject(32u);return;}
                    let base=taste_offset(atomicLoad(&control[HEAD]),id);
                    value=bitcast<i32>(atomicLoad(&fine[base+u32(arg-7)]));
                } else {value=i32((touch>>u32(arg-1))&1u);}
                istack[ints]=value;
                ints+=1u;
            }
            case 25:{if bools>=2u {bools-=1u;bstack[bools-1u]=bstack[bools-1u]&&bstack[bools];}}
            case 27:{if ints>=2u {ints-=2u;}}
            case 28:{if ints>=1u {ints-=1u;}}
            case 29:{if bools>=1u {bstack[bools-1u]=!bstack[bools-1u];}}
            case 13:{
                // Static direct sysvar address was proven by admission.
                if ints>=2u {
                    ints-=2u;let value=istack[ints];
                    switch arg {
                        case 0:{up=value;}
                        case 1:{side=value;}
                        case 2:{a.aim=value;}
                        case 3:{a.shoot=value;}
                        case 4:{a.reproduction=value;}
                        case 5:{a.make_chloroplasts=value;}
                        case 6:{a.make_slime=value;}
                        case 7:{down=value;}
                        case 8:{turn_left=value;}
                        case 9:{store_body=value;}
                        case 10:{feed_body=value;}
                        case 11:{outgoing=native_store_word(value);}
                        case 12:{shoot_val=native_store_word(value);}
                        case 13:{left_thrust=value;}
                        case 14:{req_make_shell=max(0,value);}
                        case 15:{req_make_venom=max(0,value);}
                        case 16:{req_make_poison=max(0,value);}
                        case 17:{if value!=0 {req_tie_port=clamp(abs(value),1,32000);}}
                        case 18:{if value!=0 {req_tie_port=-1;}}
                        case 19:{req_tielen=clamp(value,50,900);}
                        case 20:{req_sharenrg=clamp(value,0,99);}
                        case 21:{req_mkvirus_gene=clamp(value,0,32);}
                        case 22:{req_vshoot_power=clamp(value,0,1000);}
                        case 23:{flag_count=clamp(value,0,6);}
                        case 24:{flag_angle=clamp(value,-628,628);}
                        case 25:{flag_spread=clamp(value,0,628);}
                        case 26:{flag_beat=clamp(value,0,50);}
                        case 27:{p_hairs=clamp(value,0,3);}
                        case 28:{p_hair_pull=select(0,1,value>0);}
                        case 29:{req_drop_scent=clamp(value,0,3);}
                        case 30:{p_steal_sun=select(0,1,value>0);}
                        case 31:{p_sleep=select(0,1,value>0);}
                        case 32:{req_harpoon=clamp(value,0,100);}
                        case 33:{req_harpoon_dir=clamp(value,-628,628);}
                        case 34:{p_arm=select(0,1,value>0);}
                        case 35:{p_arm_dir=clamp(value,-628,628);}
                        case 36:{p_nest_glue=select(0,1,value>0);}
                        case 37:{p_bubbles=clamp(value,0,100);}
                        case 38:{req_share_gene=clamp(value,0,12);}
                        case 39:{p_glow=clamp(value,0,100);}
                        case 40:{p_disguise=select(0,1,value>0);}
                        default:{if !mutable_dna {reject(1u);}}
                    }
                }
            }
            default:{if !mutable_dna {reject(1u);}}
        }
    }
    let valid_info=(actuation_mode()&&a.shoot==1)
        || (virtual_mode()&&a.shoot>0&&virtual_sink(packet_kind(a.shoot)));
    if mutable_dna {
        // Venom paralysis or hibernation sleep suppresses voluntary motor/shot output.
        if cur_paralyzed>0 || p_sleep>0 {
            up=0; down=0; side=0; left_thrust=0; a.aim=0; turn_left=0; a.shoot=0;
        }
        // Virus firing when prepared virus timer has reached 1 (ready).
        if req_vshoot_power>0 && cur_virus_timer==1 && cur_virus_gene>0 && cur_paralyzed==0 && p_sleep==0 {
            a.shoot=-8;
        }
        // Allow -1 (feed), -3 (venom), -5 (poison), -8 (virus), and valid info shots.
        if a.shoot!=0 && a.shoot!=-1 && a.shoot!=-3 && a.shoot!=-5 && a.shoot!=-8 && !valid_info {a.shoot=0;}
        if a.shoot==-3 && cur_venom<=0 {a.shoot=0;}
        if a.shoot==-5 && cur_poison<=0 {a.shoot=0;}
        a.make_chloroplasts=max(0,a.make_chloroplasts);
        a.make_slime=max(0,a.make_slime);
    } else if (a.shoot!=0 && a.shoot!=-1 && !valid_info)
        || a.make_chloroplasts<0 || a.make_slime<0 {reject(1u);}
    if virtual_mode(){atomicStore(&fine[virtual_offset(id)+62u],bitcast<u32>(side));}
    if actuation_mode() {
        let packet=actuation_offset(id);
        atomicStore(&fine[packet],bitcast<u32>(up));
        atomicStore(&fine[packet+1u],bitcast<u32>(down));
        atomicStore(&fine[packet+2u],bitcast<u32>(shoot_val));
    }
    var ambient=vec2f(0);
    if cfg.ambient_impulse>0. {
        let amplitude=f32(random(id,actor.generation,0x77291a6du,0u)>>8u)/16777216.;
        let angle=TAU*f32(random(id,actor.generation,0x77291a6du,1u)>>8u)/16777216.;
        ambient=vec2f(cos(angle),sin(angle))*(amplitude*cfg.ambient_impulse);
        if (cfg.native_phase_options&2u)!=0u && dna[local+5u]!=0 {
            ambient/=native_slice_mass(actor);
        }
    }
    if private_mode() && (capabilities&512u)!=0u {
        let offset=private_commands(id);
        atomicStore(&fine[offset],u32(clamp(store_body,0,100)));
        atomicStore(&fine[offset+1u],u32(clamp(feed_body,0,100)));
    }
    if peer {atomicStore(&fine[next_port],bitcast<u32>(outgoing));}
    a.aim-=turn_left;
    var base_drive=(heading*f32(clamp(up-down,-90,90))+right*f32(clamp(side-left_thrust,-90,90)))*cfg.acceleration;
    var extra_force=vec2f(0.);
    var extra_aim=0.0;

    if mutable_dna && traveling() {
        // 1. Flagella hydrodynamics (matches flagella.rs)
        if flag_count>0 && cur_paralyzed==0 && p_sleep==0 {
            let spread_u=select(f32(flag_spread),110.0,flag_count>1 && flag_spread==0);
            let half_f=f32(flag_count-1)*0.5;
            let local_fwd=f32(clamp(up-down,-90,90));
            let local_lat=f32(clamp(left_thrust-side,-90,90));
            let cmd_mag=sqrt(local_fwd*local_fwd+local_lat*local_lat);
            var align_sum=0.0;
            var asym_sum=0.0;
            var beat_fwd=0.0;
            var beat_lat=0.0;
            var beat_torque=0.0;
            for(var fi=0;fi<flag_count;fi+=1) {
                let off_u=f32(flag_angle)+(f32(fi)-half_f)*spread_u;
                let mount=PI+off_u/200.0;
                let pf=-cos(mount);
                let pl=-sin(mount);
                let lever=sin(mount-PI);
                if cmd_mag>0.001 {
                    let al=max(0.0,pf*(local_fwd/cmd_mag)+pl*(local_lat/cmd_mag));
                    align_sum+=al;
                    asym_sum+=lever*(0.45+0.55*al);
                }
                if flag_beat>0 {
                    beat_fwd+=pf;
                    beat_lat+=pl;
                    beat_torque+=lever;
                }
            }
            if cmd_mag>0.001 {
                let boost=min(align_sum*0.18,0.55);
                extra_force+=base_drive*boost;
                extra_aim+=asym_sum*clamp(cmd_mag/30.0,0.0,2.0)*14.0;
            }
            if flag_beat>0 {
                let cnt=f32(flag_count);
                let bscale=f32(flag_beat)*(0.55+0.22*min(cnt,4.0))/max(cnt,1.0)*cfg.acceleration;
                extra_force+=(heading*beat_fwd-right*beat_lat)*bscale;
                extra_aim+=beat_torque*(f32(flag_beat)/25.0)*16.0;
            }
        }
        // 2. Swim Hairs boost & Food Puller suction
        if p_hairs>0 && cur_paralyzed==0 && p_sleep==0 {
            extra_force+=base_drive*(0.12*f32(p_hairs));
            if p_hair_pull>0 && a.prey!=NONE {
                let prey_b=bodies[base+a.prey];
                let dp=displacement(prey_b.position,actor.position);
                let dp2=dot(dp,dp);
                if dp2>0.01 && dp2<36.0 {
                    add_mailbox_impulse(a.prey,(dp/sqrt(dp2))*(0.022*f32(p_hairs)));
                }
            }
        }
        // 3. Air Bubbles upward buoyancy (-Y in screen coordinates)
        if p_bubbles>0 && p_sleep==0 {
            extra_force.y-=f32(p_bubbles)*0.00065;
        }
        // 4. Chemical Scent emission
        if req_drop_scent>0 && (atomicLoad(&control[TICK])%4u==0u) {
            emit_gpu_scent(dst_bank,actor.position,req_drop_scent);
        }
        // 5. Sticky Harpoon yank toward hunter
        var harpoon_flash=max(0,((p_flags_packed>>1)&7)-1);
        if req_harpoon>0 && a.prey!=NONE && cur_paralyzed==0 && p_sleep==0 {
            let prey_b=bodies[base+a.prey];
            let dp=displacement(prey_b.position,actor.position);
            let dp2=dot(dp,dp);
            if dp2>0.04 && dp2<100.0 {
                let pull=0.0018*f32(req_harpoon);
                add_mailbox_impulse(a.prey,(dp/sqrt(dp2))*pull);
                harpoon_flash=5;
            }
        }
        // 6. Stretchy Arm grab
        if p_arm>0 && a.prey!=NONE && cur_paralyzed==0 && p_sleep==0 {
            let prey_b=bodies[base+a.prey];
            let dp=displacement(prey_b.position,actor.position);
            let dp2=dot(dp,dp);
            if dp2>0.04 && dp2<25.0 {
                add_mailbox_impulse(a.prey,(dp/sqrt(dp2))*0.04);
            }
        }
        // 7. Glow Flash startle pulse pushing non-kin away
        if p_glow>20 && a.prey!=NONE && (atomicLoad(&control[TICK])%6u==0u) {
            let prey_b=bodies[base+a.prey];
            if prey_b.genome!=actor.genome {
                let dp=displacement(actor.position,prey_b.position);
                let dp2=dot(dp,dp);
                if dp2>0.01 && dp2<49.0 {
                    add_mailbox_impulse(a.prey,(dp/sqrt(dp2))*(0.0022*f32(p_glow)));
                }
            }
        }
        // 8. Solar Thief: steal chloroplasts from nearby autotroph
        var stolen_flag=(p_flags_packed&1);
        if p_steal_sun>0 && a.prey!=NONE && cur_paralyzed==0 && p_sleep==0 {
            let prey_b=bodies[base+a.prey];
            if prey_b.chloroplasts>0 {
                let dp=displacement(actor.position,prey_b.position);
                if dot(dp,dp)<25.0 {
                    let take=u32(min(prey_b.chloroplasts,250));
                    if take>0u {
                        atomicAdd(&fine[mailbox_offset(a.prey)+6u],take);
                        a.make_chloroplasts+=i32(take);
                        stolen_flag=1;
                    }
                }
            }
        }
        // 9. Gene Buddy: friendly gene copy to nearby kin
        var share_flash=max(0,((p_flags_packed>>4)&7)-1);
        if req_share_gene>0 && a.prey!=NONE && (atomicLoad(&control[TICK])%10u==0u) {
            let prey_b=bodies[base+a.prey];
            if prey_b.genome==actor.genome {
                let dp=displacement(actor.position,prey_b.position);
                if dot(dp,dp)<25.0 {
                    let packed=(id&0xffffu)|((u32(req_share_gene)&0xffu)<<16u)|(1u<<24u)|(1u<<31u);
                    let mb=mailbox_offset(a.prey)+2u;
                    if atomicCompareExchangeWeak(&fine[mb],0u,packed).exchanged {}
                    share_flash=5;
                }
            }
        }
        // 10. Color Disguise: copy nearest visible organism's species
        if p_disguise>0 && g.disguise_genome>=0 {
            p_disguise_genome=g.disguise_genome;
        } else if p_disguise==0 {
            p_disguise_genome=-1;
        }
        // 11. Tie claim / break / energy-share signaling
        if req_tie_port<0 && cur_tie_partner>=0 {
            atomicOr(&fine[mailbox_offset(u32(cur_tie_partner))+7u],1u);
        } else if req_tie_port>0 && cur_tie_partner<0 && a.prey!=NONE {
            let prey_b=bodies[base+a.prey];
            let dp=displacement(actor.position,prey_b.position);
            if dot(dp,dp)<36.0 {
                let claim=(id&0xffffu)|((u32(req_tie_port)&0x7fffu)<<16u)|(1u<<31u);
                if atomicCompareExchangeWeak(&fine[mailbox_offset(a.prey)+3u],0u,claim).exchanged {}
            }
        }
        if req_sharenrg>0 && cur_tie_partner>=0 {
            atomicOr(&fine[mailbox_offset(u32(cur_tie_partner))+7u],2u);
        }

        let tc_prev=(p_flags_packed>>8)&255;
        let infected_bit=(p_flags_packed>>16)&1;
        p_flags_packed=(stolen_flag&1)|((harpoon_flash&7)<<1)|((share_flash&7)<<4)|((tc_prev&255)<<8)|(infected_bit<<16);

        // Write updated persistent ext[0..32] + command scratch ext[32..40] into candidate bank.
        dna[ext_dst+0u]=cur_shell;
        dna[ext_dst+1u]=cur_venom;
        dna[ext_dst+2u]=cur_poison;
        dna[ext_dst+3u]=cur_paralyzed;
        dna[ext_dst+4u]=cur_poisoned;
        dna[ext_dst+5u]=cur_tie_partner;
        dna[ext_dst+6u]=cur_tie_partner_gen;
        dna[ext_dst+7u]=cur_tie_port;
        dna[ext_dst+8u]=cur_tie_rest_len;
        dna[ext_dst+9u]=cur_tie_age;
        dna[ext_dst+10u]=cur_virus_timer;
        dna[ext_dst+11u]=cur_virus_gene;
        dna[ext_dst+12u]=flag_count;
        dna[ext_dst+13u]=flag_angle;
        dna[ext_dst+14u]=flag_spread;
        dna[ext_dst+15u]=flag_beat;
        dna[ext_dst+16u]=p_hairs;
        dna[ext_dst+17u]=p_hair_pull;
        dna[ext_dst+18u]=p_steal_sun;
        dna[ext_dst+19u]=p_sleep;
        dna[ext_dst+20u]=p_arm;
        dna[ext_dst+21u]=p_arm_dir;
        dna[ext_dst+22u]=p_nest_glue;
        dna[ext_dst+23u]=p_bubbles;
        dna[ext_dst+24u]=p_glow;
        dna[ext_dst+25u]=p_disguise;
        dna[ext_dst+26u]=p_disguise_genome;
        dna[ext_dst+27u]=pack_count;
        dna[ext_dst+28u]=smell_food;
        dna[ext_dst+29u]=smell_danger;
        dna[ext_dst+30u]=smell_turn;
        dna[ext_dst+31u]=p_flags_packed;
        dna[ext_dst+32u]=req_make_shell;
        dna[ext_dst+33u]=req_make_venom;
        dna[ext_dst+34u]=req_make_poison;
        dna[ext_dst+35u]=req_tie_port;
        dna[ext_dst+36u]=req_tielen;
        dna[ext_dst+37u]=req_sharenrg;
        dna[ext_dst+38u]=req_mkvirus_gene;
        dna[ext_dst+39u]=req_vshoot_power;
    }

    a.aim+=i32(round(extra_aim));
    a.force=base_drive+extra_force+g.repel+ambient;
    a.contact_shift=g.contact_shift;
    proposal[id]=a;
    count(0u,1u);
}

@compute @workgroup_size(64)
fn publish_peer_ports(@builtin(global_invocation_id) invocation:vec3u){
    let id=invocation.x;
    if id>=cfg.capacity || failed(){return;}
    let old=bodies[source()+id];
    let base=destination();
    let b=bodies[base+id];
    let bank=1u-atomicLoad(&control[HEAD]);
    let n=peer_offset(bank,id);
    if b.alive==0u || old.alive==0u || old.generation!=b.generation {
        // A newborn cannot inherit its previous slot occupant's sensors.
        // Births currently clear candidate state before this dispatch as well.
        clear_peer_row(n);
        if virtual_mode(){clear_taste_row(bank,id);}
        return;
    }
    let cap=u32(dna[b.genome*6u+4u]);
    if (cap&PEER_READ)==0u {
        atomicStore(&fine[n+1u],0u);
        atomicStore(&fine[n+3u],0u);
        atomicStore(&fine[n+4u],0u);
        return;
    }
    let heading=vec2f(cos(b.heading),sin(b.heading));
    let g=find_geometry(id,base,b,heading,vec2f(-heading.y,heading.x),0u,false,false,false);
    var peer_id=g.prey;
    var generation=g.prey_generation;
    if peer_id==NONE {
        let contact=atomicLoad(&fine[n+3u]);
        peer_id=select(NONE,contact-1u,contact!=0u);
        generation=atomicLoad(&fine[n+4u]);
    }
    var value=0u;
    if peer_id!=NONE && peer_id<cfg.capacity && peer_id!=id {
        let selected=bodies[base+peer_id];
        if selected.alive!=0u && selected.generation==generation {
            let prior=bodies[source()+peer_id];
            // Read only the outgoing word, never a sibling's incoming
            // candidate. A newly reused source owns neutral output.
            if prior.alive!=0u && prior.generation==generation {
                value=atomicLoad(&fine[peer_offset(bank,peer_id)]);
            }
        } else {peer_id=NONE;}
    } else {peer_id=NONE;}
    atomicStore(&fine[n+1u],value);
    atomicStore(&fine[n+3u],select(0u,peer_id+1u,peer_id!=NONE));
    atomicStore(&fine[n+4u],select(0u,generation,peer_id!=NONE));
}

fn settle_work_actor(invocation:u32)->u32 {
    if cfg.schedule.x==0u {return invocation;}
    let step=(mix32(cfg.seed^mix32(atomicLoad(&control[TICK])+0x501b82bdu))|1u)&cfg.schedule.y;
    let shift=mix32(cfg.seed^mix32(atomicLoad(&control[TICK])+0x98fe3197u))&cfg.schedule.y;
    // A bijection over the next power of two. Cycle-walk gives a bijection
    // on the actual non-power-of-two slot set; no actor becomes stranded
    // because its starting slot is in the admitted subset.
    var mapped=invocation;
    for(var attempt=0u;attempt<=cfg.schedule.y;attempt+=1u) {
        mapped=(step*mapped+shift)&cfg.schedule.y;
        if mapped<cfg.capacity {return mapped;}
    }
    reject(16u);
    return NONE;
}

@compute @workgroup_size(64)
fn settle(@builtin(global_invocation_id) invocation:vec3u) {
    if invocation.x>=cfg.capacity || failed(){return;}
    let id=settle_work_actor(invocation.x);
    if id==NONE {return;}
    let a=proposal[id];
    if a.shoot!=-1 || a.prey==NONE || a.prey==id {return;}
    let eater=bodies[source()+id];
    let prey=bodies[source()+a.prey];
    if eater.alive==0u || prey.alive==0u || prey.generation!=a.prey_generation {return;}
    let delta=displacement(eater.position,prey.position);
    let reach=cfg.bite_reach+select(0.,eater.radius+prey.radius,cfg.native_units_per_device>0.);
    if dot(delta,delta)>reach*reach {return;}
    count(2u,1u);
    var available=atomicLoad(&donors[a.prey]);
    loop {
        if available<=0 {return;}
        let take=min(available,cfg.bite_units);
        let result=atomicCompareExchangeWeak(&donors[a.prey],available,available-take);
        if result.exchanged {
            proposal[id].accepted=take;
            count(3u,1u);
            count(4u,u32(take));
            return;
        }
        available=result.old_value;
    }
}

struct Flight {
    position: vec2f,
    velocity: vec2f,
    phase: u32,
    ticks_left: u32,
    owner: u32,
    generation: u32,
    payload: i32,
    power: i32,
    initial_ticks: u32,
}
struct Impact {fraction:f32,target_id:u32,target_generation:u32}

fn make_energy_launch(actor:u32,owner:Body,origin:vec2f,prior_motion:vec2f)->Flight {
    let forward=vec2f(cos(owner.heading),sin(owner.heading));
    let body=f32(max(10,owner.food))/10.;
    let lifetime=clamp(u32(round(log(body)*60.+41.))/40u,1u,13u);
    let estimated=clamp(i32(round(20.+body/5.)),1,1000);
    let power=select(i32(lifetime*40u),estimated,(cfg.transport.w&6u)!=0u);
    return Flight(wrap(origin+forward*owner.radius),
                  prior_motion+forward*(40./cfg.native_units_per_device),
                  1u,lifetime,actor,owner.generation,0,power,lifetime);
}

fn read_flight(row:u32)->Flight {
    let at=row*FLIGHT_WORDS;
    let phase=atomicLoad(&fine[at+4u]);
    if phase==0u {return Flight(vec2f(0.),vec2f(0.),0u,0u,0u,0u,0,0,0u);}
    return Flight(
        vec2f(bitcast<f32>(atomicLoad(&fine[at])),bitcast<f32>(atomicLoad(&fine[at+1u]))),
        vec2f(bitcast<f32>(atomicLoad(&fine[at+2u])),bitcast<f32>(atomicLoad(&fine[at+3u]))),
        phase,atomicLoad(&fine[at+5u]),atomicLoad(&fine[at+6u]),atomicLoad(&fine[at+7u]),
        bitcast<i32>(atomicLoad(&fine[at+8u])),bitcast<i32>(atomicLoad(&fine[at+9u])),
        atomicLoad(&fine[at+11u])
    );
}
fn write_flight(row:u32,slot:u32,f:Flight) {
    let at=row*FLIGHT_WORDS;
    atomicStore(&fine[at+4u],f.phase);
    if f.phase==0u {return;}
    atomicStore(&fine[at],bitcast<u32>(f.position.x));
    atomicStore(&fine[at+1u],bitcast<u32>(f.position.y));
    atomicStore(&fine[at+2u],bitcast<u32>(f.velocity.x));
    atomicStore(&fine[at+3u],bitcast<u32>(f.velocity.y));
    atomicStore(&fine[at+5u],f.ticks_left);
    atomicStore(&fine[at+6u],f.owner);
    atomicStore(&fine[at+7u],f.generation);
    atomicStore(&fine[at+8u],bitcast<u32>(f.payload));
    atomicStore(&fine[at+9u],bitcast<u32>(f.power));
    atomicStore(&fine[at+10u],slot);
    atomicStore(&fine[at+11u],f.initial_ticks);
}

fn impact_candidate(f:Flight,id:u32,b:Body,hit:ptr<function,Impact>){
    if b.alive==0u || (id==f.owner && b.generation==f.generation) {return;}
    let center=displacement(f.position,b.position);
    let c=dot(center,center)-b.radius*b.radius;
    var fraction=0.;
    if c>0. {
        let step_vec=select(f.velocity,f.velocity-b.velocity,(cfg.transport.w&1u)!=0u);
        let aa=dot(step_vec,step_vec);
        if aa<=0.00000001 {return;}
        let bb=dot(center,step_vec);
        let discriminant=bb*bb-aa*c;
        if bb<=0. || discriminant<0. {return;}
        fraction=(bb-sqrt(discriminant))/aa;
    }
    if fraction>=0. && fraction<=1. && (
        fraction<(*hit).fraction || (fraction==(*hit).fraction && id<(*hit).target_id)) {
        (*hit)=Impact(fraction,id,b.generation);
    }
}
fn find_impact(f:Flight,base:u32)->Impact {
    var hit=Impact(2.,NONE,0u);
    if cfg.geometry==0u {
        for(var id=0u;id<cfg.capacity;id+=1u){impact_candidate(f,id,bodies[base+id],&hit);}
    } else {
        let center=cell_of(f.position);
        for(var y=0u;y<min(cfg.cell_dimensions.y,3u);y+=1u){
            for(var x=0u;x<min(cfg.cell_dimensions.x,3u);x+=1u){
                let cell=flatten(vec2u(
                    cell_axis_neighbour(center.x,x,cfg.cell_dimensions.x),
                    cell_axis_neighbour(center.y,y,cfg.cell_dimensions.y)))*cfg.words_per_cell;
                for(var word=0u;word<cfg.words_per_cell;word+=1u){
                    for(var mask=atomicLoad(&cells[cell+word]);mask!=0u;mask&=mask-1u){
                        let id=word*32u+firstTrailingBit(mask);
                        impact_candidate(f,id,bodies[base+id],&hit);
                    }
                }
            }
        }
    }
    return hit;
}

fn publish_taste(hit:Impact,base:u32,f:Flight,kind:i32){
    let struck=bodies[base+hit.target_id];
    if struck.alive==0u || struck.generation!=hit.target_generation {reject(32u);return;}
    let direction=event_direction(struck,f.position-f.velocity,false);
    if direction==0u {return;}
    let row=taste_offset(1u-atomicLoad(&control[HEAD]),hit.target_id)+firstTrailingBit(direction)-1u;
    loop {
        let claim=atomicCompareExchangeWeak(&fine[row],0u,bitcast<u32>(kind));
        if claim.exchanged||claim.old_value!=0u {return;}
    }
}
fn claim_actuation(hit:Impact,base:u32,kind:i32,value:i32){
    let struck=bodies[base+hit.target_id];
    if struck.alive==0u || struck.generation!=hit.target_generation {reject(32u);return;}
    let pending=actuation_offset(hit.target_id);
    let virtual_cell=virtual_offset(hit.target_id);
    var cell=pending+3u;
    if kind!=1 {
        if !virtual_mode(){reject(32u);return;}
        if kind==2 {cell=virtual_cell;}
        else if kind==4 {cell=virtual_cell+1u;}
        else if kind>=40 && kind<=99 {cell=virtual_cell+2u+u32(kind-40);}
        else {reject(32u);return;}
    }
    // Zero payload is a valid destructive overwrite of the local command.
    // The entire value wins atomically, and the same lane publishes its
    // recipient generation before the later apply_totals dispatch.
    let word=u32(value+32001);
    loop {
        let claim=atomicCompareExchangeWeak(&fine[cell],0u,word);
        if claim.exchanged {
            atomicStore(&fine[pending+4u],hit.target_generation);
            if kind>=40 {
                let address=u32(kind-40);
                atomicOr(&fine[virtual_cell+63u+address/32u],1u<<(address%32u));
            }
            actuation_tally(1u,1u);
            return;
        }
        if claim.old_value!=0u {actuation_tally(2u,1u);return;}
    }
}
fn reserve_donor(index:u32,request:i32)->i32 {
    var available=atomicLoad(&donors[index]);
    loop {
        if available<=0 || request<=0 {return 0;}
        let take=min(available,request);
        let result=atomicCompareExchangeWeak(&donors[index],available,available-take);
        if result.exchanged {return take;}
        available=result.old_value;
    }
    return 0;
}

@compute @workgroup_size(64)
fn energy_flights(@builtin(global_invocation_id) invocation:vec3u) {
    let row=invocation.x;
    if row>=flight_count() || failed(){return;}
    // Permutes dispatch ownership only. It does not assign a winning claim.
    let actor=settle_work_actor(row%cfg.capacity);
    if actor==NONE {return;}
    let ring=row/cfg.capacity;
    let slot=ring*cfg.capacity+actor;
    let read_bank=atomicLoad(&control[HEAD])*flight_count();
    let write_bank=flight_count()-read_bank;
    var f=read_flight(read_bank+slot);
    let base=source();
    let owner=bodies[base+actor];
    if (cfg.transport.w&8u)==0u && ring==atomicLoad(&control[TICK])%cfg.transport.y
        && owner.alive!=0u && proposal[actor].shoot==-1 {
        if f.phase!=0u {reject(16u);return;}
        f=make_energy_launch(actor,owner,owner.position,owner.velocity);
        flight_tally(0u,1u);
    }
    if f.phase==0u {write_flight(write_bank+slot,slot,f);return;}
    if f.ticks_left==0u {reject(16u);return;}
    let hit=find_impact(f,base);
    if f.phase==ACTUATION_PHASE {
        if !actuation_mode() || !(f.power==1||(virtual_mode()&&virtual_sink(f.power)))
            || abs(f.payload)>32000 {reject(32u);return;}
        if hit.target_id!=NONE {
            if virtual_mode(){publish_taste(hit,base,f,f.power);}
            if f.power==340 {virtual_tally(0u);}
            else if f.power == -8 {virtual_tally(1u);}
            else {claim_actuation(hit,base,f.power,f.payload);}
            f.phase=0u;
        } else if f.ticks_left==1u {
            actuation_tally(3u,1u);
            f.phase=0u;
        } else {
            f.position=wrap(f.position+f.velocity);
            f.ticks_left-=1u;
        }
        write_flight(write_bank+slot,slot,f);
        return;
    }
    if f.phase==VIRUS_PHASE || f.phase==VENOM_PHASE || f.phase==POISON_PHASE {
        if !mutable_dna_mode() {reject(32u);return;}
        if hit.target_id!=NONE {
            let head=atomicLoad(&control[HEAD]);
            let struck_actor=bodies[base+hit.target_id];
            let target_ext=slot_ext_base(head,hit.target_id);
            let target_shell=dna[target_ext+0u];
            if f.phase==VIRUS_PHASE {
                if struck_actor.slime_tenths<max(f.power,1)*200 {
                    let packed=(f.owner&0xffffu)|((u32(max(1,f.payload))&0xffu)<<16u)|(1u<<31u);
                    if atomicCompareExchangeWeak(&fine[mailbox_offset(hit.target_id)+2u],0u,packed).exchanged {}
                }
            } else if f.phase==VENOM_PHASE {
                if target_shell<max(f.power,1)*4 {
                    let dur=u32(clamp(f.power*2,8,80));
                    atomicMax(&fine[mailbox_offset(hit.target_id)+0u],dur);
                }
            } else if f.phase==POISON_PHASE {
                if target_shell<max(f.power,1)*4 {
                    let dur=u32(clamp(f.power*2,8,80));
                    atomicMax(&fine[mailbox_offset(hit.target_id)+1u],dur);
                }
            }
            f.phase=0u;
        } else if f.ticks_left==1u {
            f.phase=0u;
        } else {
            f.position=wrap(f.position+f.velocity);
            f.ticks_left-=1u;
        }
        write_flight(write_bank+slot,slot,f);
        return;
    }
    if hit.target_id!=NONE {
        if virtual_mode(){publish_taste(hit,base,f,select(-2,-1,f.phase==1u));}
        let native_return=(cfg.transport.w&2u)!=0u;
        let native_dose=(cfg.transport.w&6u)!=0u;
        let left=f32(f.ticks_left)/f32(max(1u,f.initial_ticks));
        let decay=atan(left*40.)/atan(40.);
        let struck_actor=bodies[base+hit.target_id];
        if f.phase==1u {
            count(2u,1u);
            flight_tally(2u,1u);
            let total=f.initial_ticks;
            var requested=select(max(1,f.power*i32(f.ticks_left)/i32(total)),
                max(1,i32(round(f32(f.power)*decay*0.90))),native_dose);
            if mutable_dna_mode() {
                let target_ext=slot_ext_base(atomicLoad(&control[HEAD]),hit.target_id);
                let target_shell=dna[target_ext+0u];
                let target_poison=dna[target_ext+2u];
                let target_sleep=dna[target_ext+19u];
                if target_shell>0 {
                    requested=max(1,requested-min(requested/2,target_shell));
                }
                if target_sleep>0 {
                    requested=max(1,requested/2);
                }
                if target_poison>10 && f.owner<cfg.capacity {
                    atomicOr(&fine[mailbox_offset(f.owner)+7u],4u);
                }
            }
            let taken=reserve_donor(hit.target_id,requested);
            if taken>0 {
                flight_tally(3u,1u);
                flight_tally(4u,u32(taken));
                let body_loss=u32(taken/10);
                atomicAdd(&fine[ledger_offset()+cfg.capacity+hit.target_id],body_loss);
                let at=f.position+f.velocity*hit.fraction;
                let returned=struck_actor.velocity*1.5-f.velocity;
                let lifetime=min(22u,total*2u);
                f=Flight(wrap(at),returned,2u,lifetime,hit.target_id,
                         struck_actor.generation,taken,f.power,lifetime);
            } else {f.phase=0u;}
        } else {
            flight_tally(5u,1u);
            let recovered=select(f.payload*95/100,i32(f32(f.payload)*decay*0.95),native_return);
            let lost=f.payload-recovered;
            atomicAdd(&fine[ledger_offset()+hit.target_id],u32(recovered));
            count(11u,u32(lost));
            if recovered>0 {count(3u,1u);count(4u,u32(recovered));}
            f.phase=0u;
        }
    } else if f.ticks_left==1u {
        if f.phase==2u {
            flight_tally(6u,1u);
            count(11u,u32(f.payload));
        } else {flight_tally(1u,1u);}
        f.phase=0u;
    } else {
        f.position=wrap(f.position+f.velocity);
        f.ticks_left-=1u;
    }
    write_flight(write_bank+slot,slot,f);
}

@compute @workgroup_size(64)
fn apply_totals(@builtin(global_invocation_id) invocation:vec3u) {
    let id=invocation.x;
    if id>=cfg.capacity || failed(){return;}
    let a=proposal[id];
    let next=destination();
    var b=bodies[source()+id];
    if b.alive==0u {
        atomicStore(&vacancies[id],1u);
        if mutable_dna_mode() {
            let dst_bank=1u-atomicLoad(&control[HEAD]);
            let dst=slot_dna_base(dst_bank,id);
            dna[dst]=0;
            dna[dst+1u]=0;
            clear_slot_ext(dst_bank,id);
        }
        bodies[next+id]=b;
        return;
    }
    var available_energy=b.energy;
    var incoming=a.accepted;
    if traveling() {
        available_energy=atomicLoad(&donors[id]);
        incoming=i32(atomicLoad(&fine[ledger_offset()+id]));
        let body_loss=min(b.food,i32(atomicLoad(&fine[ledger_offset()+cfg.capacity+id])));
        b.food-=body_loss;
        count(11u,u32(body_loss));
    } else {
        b.food=atomicLoad(&donors[id]);
    }
    let vegetable=dna[b.genome*6u+5u]!=0;
    let has_cycle=cfg.day_ticks+cfg.dark_ticks!=0u;
    // Explicit integer resident semantics: in the dynamic mode, the same
    // spatial light drives the genome and funds photosynthesis; installed
    // chloroplasts affect the next tick, not their own construction tick.
    var light=0;
    if cfg.native_photosynthesis==0u && vegetable && lit(b.position) {
        light=select(cfg.photosynthesis,
            (cfg.photosynthesis*min(b.chloroplasts,16000)+15999)/16000,
            has_cycle);
    }
    let plant_stock=light*i32(cfg.plant_body_permille)/1000;
    b.food+=plant_stock;
    let gross=available_energy+incoming+light-plant_stock;
    let available=select(gross,min(gross,32000),private_mode());
    if private_mode() && gross>available {count(11u,u32(gross-available));}
    let sleep_active=mutable_dna_mode() && dna[slot_ext_base(1u-atomicLoad(&control[HEAD]),id)+19u]>0;
    let eff_upkeep=select(cfg.upkeep,cfg.upkeep/4,sleep_active);
    let cost=min(available,eff_upkeep);
    b.energy=available-cost;
    let lethal=traveling() && (available_energy<=0 || b.food<=0);
    if b.energy>CELL_LIMIT || b.food<0 || b.food>CELL_LIMIT {reject(2u);return;}
    count(9u,u32(light));
    count(10u,u32(cost));
    if b.energy==0 || lethal {
        b.alive=0u;
        count(11u,u32(b.energy+b.food+b.chloroplasts+b.slime_tenths));
        b.energy=0;
        b.food=0;
        b.chloroplasts=0;
        b.slime_tenths=0;
        b.waste=0;
        b.radius_pad=0u;
        clear_private(id);
        if peer_mode(){clear_peer_row(peer_offset(1u-atomicLoad(&control[HEAD]),id));}
        if mutable_dna_mode() {
            let dst_bank=1u-atomicLoad(&control[HEAD]);
            let dst=slot_dna_base(dst_bank,id);
            dna[dst]=0;
            dna[dst+1u]=0;
            clear_slot_ext(dst_bank,id);
        }
        atomicStore(&vacancies[id],1u);
        count(7u,1u);
        bodies[next+id]=b;
        return;
    }
    atomicStore(&vacancies[id],0u);
    // Convert energy into actual persistent material, without creating
    // resources at a cap, overdraft or when a vegetable tries unaffordable work.
    let matched_zero_cost=cfg.schedule.z!=0u && vegetable;
    let requested=min(a.make_chloroplasts,32000-b.chloroplasts);
    let chloroplast_build=select(min(requested,max(b.energy-100,0)),
        select(0,requested,b.energy>=100),matched_zero_cost);
    b.chloroplasts+=chloroplast_build;
    if matched_zero_cost {
        // Molecules synthesized from environmental matter are not a donor
        // balance top-up. Each increment has a separate committed source.
        if chloroplast_build!=0 {
            atomicAdd(&control[CHLOROPLAST_SCRATCH],u32(chloroplast_build));
        }
    } else {
        b.energy-=chloroplast_build;
    }
    let slime_build=min(min(a.make_slime,2000-b.slime_tenths),max(b.energy-1,0));
    b.slime_tenths+=slime_build;
    b.energy-=slime_build;
    b.waste=min(32000,b.waste+cost+slime_build);
    if cfg.native_units_per_device>0. {b.radius=native_radius(b.food,b.chloroplasts);}
    if mutable_dna_mode() {
        b.age=min(b.age+1u,999999u);
    } else {
        if b.age==NONE || (cfg.native_photosynthesis!=0u && b.age>=1000000u) {reject(8u);return;}
        b.age+=1u;
    }
    var force=a.force;
    if actuation_mode(){
        let scratch=actuation_offset(id);
        let encoded_claim=atomicLoad(&fine[scratch+3u]);
        let ext=virtual_offset(id);
        var down_claim=0u;
        var side_claim=0u;
        var lower=0u;
        var upper=0u;
        if virtual_mode(){
            down_claim=atomicLoad(&fine[ext]);
            side_claim=atomicLoad(&fine[ext+1u]);
            lower=atomicLoad(&fine[ext+63u]);
            upper=atomicLoad(&fine[ext+64u]);
        }
        if encoded_claim!=0u||down_claim!=0u||side_claim!=0u||lower!=0u||upper!=0u {
            if atomicLoad(&fine[scratch+4u])!=b.generation
                || max(encoded_claim,max(down_claim,side_claim))>64001u {reject(32u);return;}
            let up=bitcast<i32>(atomicLoad(&fine[scratch]));
            let dn=bitcast<i32>(atomicLoad(&fine[scratch+1u]));
            let new_up=select(up,i32(encoded_claim)-32001,encoded_claim!=0u);
            let new_dn=select(dn,i32(down_claim)-32001,down_claim!=0u);
            let correction=clamp(new_up-new_dn,-90,90)-clamp(up-dn,-90,90);
            let direction=vec2f(cos(b.heading),sin(b.heading));
            force+=direction*(f32(correction)*cfg.acceleration);
            if side_claim!=0u {
                let prior_side=bitcast<i32>(atomicLoad(&fine[ext+62u]));
                let side_shift=clamp(i32(side_claim)-32001,-90,90)-clamp(prior_side,-90,90);
                force+=vec2f(-direction.y,direction.x)*(f32(side_shift)*cfg.acceleration);
            }
            if virtual_mode(){
                let memory=private_offset(1u-atomicLoad(&control[HEAD]),id);
                for(var bank=0u;bank<2u;bank+=1u){
                    for(var mask=select(lower,upper,bank==1u);mask!=0u;mask&=mask-1u){
                        let address=bank*32u+firstTrailingBit(mask);
                        if address>=60u {reject(32u);return;}
                        let claim=atomicLoad(&fine[ext+2u+address]);
                        if claim==0u||claim>64001u {reject(32u);return;}
                        atomicStore(&fine[memory+address],bitcast<u32>(i32(claim)-32001));
                    }
                }
            }
        }
    }
    var biome_drag_mul=1.0;
    let biome_count=min(cfg.env_counts.y,16u);
    for(var bi=0u;bi<biome_count;bi+=1u) {
        let geo=cfg.biomes_geo[bi];
        let param=cfg.biomes_param[bi];
        let r=geo.z;
        if r<=0.0 {continue;}
        let delta=b.position-geo.xy;
        let d2=dot(delta,delta);
        if d2>r*r {continue;}
        let norm=sqrt(d2)/r;
        let strength=clamp(1.0-0.65*norm,0.35,1.0);
        let kind=u32(round(geo.w));
        if kind==2u {
            // ThermalVent: supplies ambient energy
            b.energy=min(32000,b.energy+i32(round(param.x*strength)));
        } else if kind==3u {
            // FluidCurrent: directional flow force
            force+=param.xy*strength;
        } else if kind==4u {
            // ViscosityZone: extra hydrodynamic drag
            biome_drag_mul=max(biome_drag_mul,1.0+(param.x-1.0)*strength);
        } else if kind==5u {
            // ToxinPocket: energy drain + metabolic waste
            let dmg=i32(round(param.x*strength));
            b.energy=max(1,b.energy-dmg);
            b.waste=min(32000,b.waste+i32(round(param.y*strength)));
        }
    }
    var extra_aim_jitter=0;
    var nest_anchor=false;
    if mutable_dna_mode() && traveling() {
        let head=atomicLoad(&control[HEAD]);
        let dst_bank=1u-head;
        let ext=slot_ext_base(dst_bank,id);
        let mb=mailbox_offset(id);

        // 1. Build shell, venom, and poison from energy reserves
        var cur_shell=dna[ext+0u];
        var cur_venom=dna[ext+1u];
        var cur_poison=dna[ext+2u];
        let req_shell=dna[ext+32u];
        let req_venom=dna[ext+33u];
        let req_poison=dna[ext+34u];
        if req_shell>0 {
            let add_s=min(min(req_shell,32000-cur_shell),max(b.energy-10,0));
            cur_shell+=add_s;
            b.energy-=add_s;
        }
        if req_venom>0 {
            let add_v=min(min(req_venom,32000-cur_venom),max(b.energy-10,0));
            cur_venom+=add_v;
            b.energy-=add_v;
        }
        if req_poison>0 {
            let add_p=min(min(req_poison,32000-cur_poison),max(b.energy-10,0));
            cur_poison+=add_p;
            b.energy-=add_p;
        }
        // Deduct ammo if venom (-3) or poison (-5) shot is firing this tick
        if a.shoot==-3 && cur_venom>0 {cur_venom=max(0,cur_venom-min(cur_venom,40));}
        if a.shoot==-5 && cur_poison>0 {cur_poison=max(0,cur_poison-min(cur_poison,40));}

        // 2. Apply incoming venom paralysis & poison effects from atomic mailbox
        let mb_flags=atomicLoad(&fine[mb+7u]);
        var cur_para=max(0,dna[ext+3u]-1);
        let in_para=i32(atomicLoad(&fine[mb+0u]));
        if in_para>cur_para {cur_para=min(in_para,200);}

        var cur_pois=max(0,dna[ext+4u]-1);
        let in_pois=i32(atomicLoad(&fine[mb+1u]));
        if in_pois>cur_pois {cur_pois=min(in_pois,200);}
        if (mb_flags&4u)!=0u {cur_pois=max(cur_pois,25);} // reactive poison defense
        if cur_pois>0 {
            b.energy=max(1,b.energy-4);
            extra_aim_jitter=i32(random(id,b.generation,0x51a7beefu,0u)%161u)-80;
        }

        // 3. Apply stolen chloroplasts (Solar Thief debit)
        let stolen_chlr=i32(atomicLoad(&fine[mb+6u]));
        if stolen_chlr>0 {
            b.chloroplasts=max(0,b.chloroplasts-stolen_chlr);
        }

        // 4. Apply inter-organism physical impulses (Harpoon, Hair Pull, Arm, Glow)
        let qx=bitcast<i32>(atomicLoad(&fine[mb+4u]));
        let qy=bitcast<i32>(atomicLoad(&fine[mb+5u]));
        if qx!=0 || qy!=0 {
            force+=vec2f(f32(qx),f32(qy))/4096.0;
        }

        // 5. Sticky Slime Nest anchor when packcount >= 2
        if dna[ext+22u]>0 && dna[ext+27u]>=2 {
            nest_anchor=true;
        }

        // 6. Ties lifecycle, Hooke spring physics, and symmetric energy sharing
        var t_partner=dna[ext+5u];
        var t_gen=dna[ext+6u];
        var t_port=dna[ext+7u];
        var t_rest=dna[ext+8u];
        var t_age=dna[ext+9u];
        let req_tie=dna[ext+35u];
        let req_tielen=dna[ext+36u];
        let req_sharenrg=dna[ext+37u];

        if req_tie<0 || (mb_flags&1u)!=0u {
            t_partner=-1; t_gen=0; t_port=0; t_age=0;
        }
        if t_partner>=0 {
            let pid=u32(t_partner);
            if pid>=cfg.capacity || pid==id {
                t_partner=-1; t_gen=0; t_port=0; t_age=0;
            } else {
                let partner=bodies[source()+pid];
                if partner.alive==0u || i32(partner.generation)!=t_gen {
                    t_partner=-1; t_gen=0; t_port=0; t_age=0;
                } else {
                    let dp=displacement(b.position,partner.position);
                    let dist=length(dp);
                    if dist>10.5 {
                        // Overstretched tie snaps
                        t_partner=-1; t_gen=0; t_port=0; t_age=0;
                    } else {
                        if req_tielen>0 {t_rest=req_tielen;}
                        let rest_dev=max(0.5,f32(max(t_rest,100))/100.0);
                        let k_spring=select(0.015,0.05,t_age>=20);
                        if dist>0.001 {
                            force+=(dp/dist)*((dist-rest_dev)*k_spring);
                        }
                        t_age=min(t_age+1,32000);
                        // Symmetric energy sharing (conserves total energy using frozen source bank)
                        if req_sharenrg>0 || (mb_flags&2u)!=0u {
                            let my_src=bodies[source()+id].energy;
                            let diff=partner.energy-my_src;
                            let transfer=clamp(diff/10,-200,200);
                            b.energy=clamp(b.energy+transfer,1,32000);
                        }
                    }
                }
            }
        } else {
            // Check incoming tie claim first, then outgoing tie claim
            let in_claim=atomicLoad(&fine[mb+3u]);
            if (in_claim&0x80000000u)!=0u {
                let cid=in_claim&0xffffu;
                let cport=i32((in_claim>>16u)&0x7fffu);
                if cid<cfg.capacity && cid!=id {
                    let cbody=bodies[source()+cid];
                    if cbody.alive!=0u {
                        t_partner=i32(cid);
                        t_gen=i32(cbody.generation);
                        t_port=max(1,cport);
                        t_rest=i32(clamp(length(displacement(b.position,cbody.position))*100.0,100.0,600.0));
                        t_age=0;
                    }
                }
            } else if req_tie>0 && a.prey!=NONE && a.prey<cfg.capacity {
                // Confirm we won the tie claim on prey
                let prey_claim=atomicLoad(&fine[mailbox_offset(a.prey)+3u]);
                if (prey_claim&0x80000000u)!=0u && (prey_claim&0xffffu)==id {
                    let pbody=bodies[source()+a.prey];
                    if pbody.alive!=0u {
                        t_partner=i32(a.prey);
                        t_gen=i32(pbody.generation);
                        t_port=req_tie;
                        t_rest=i32(clamp(length(displacement(b.position,pbody.position))*100.0,100.0,600.0));
                        t_age=0;
                    }
                }
            }
        }

        // 7. Virus build timer & firing reset
        var v_timer=dna[ext+10u];
        var v_gene=dna[ext+11u];
        let req_mkvirus=dna[ext+38u];
        if a.shoot==-8 {
            // Fired virus this tick
            v_timer=0;
            v_gene=0;
        } else if v_timer>1 {
            v_timer-=1;
        } else if v_timer==0 && req_mkvirus>0 {
            v_gene=req_mkvirus;
            v_timer=15;
        }

        dna[ext+0u]=cur_shell;
        dna[ext+1u]=cur_venom;
        dna[ext+2u]=cur_poison;
        dna[ext+3u]=cur_para;
        dna[ext+4u]=cur_pois;
        dna[ext+5u]=t_partner;
        dna[ext+6u]=t_gen;
        dna[ext+7u]=t_port;
        dna[ext+8u]=t_rest;
        dna[ext+9u]=t_age;
        dna[ext+10u]=v_timer;
        dna[ext+11u]=v_gene;
    }
    var v=b.velocity*(cfg.drag/biome_drag_mul)+force;
    if nest_anchor {v*=0.15;}
    let speed=length(v);
    if speed>cfg.maximum_speed {v*=cfg.maximum_speed/speed;}
    let center=select(b.position,b.position+a.contact_shift,(cfg.native_phase_options&1u)!=0u);
    var p=wrap(center+v);
    // 8. Local Teleporters (up to 16) with 20-tick anti-ping-pong cooldown
    if mutable_dna_mode() && traveling() {
        let ext=slot_ext_base(1u-atomicLoad(&control[HEAD]),id);
        var fp=dna[ext+31u];
        var tc=(fp>>8)&255;
        if tc>0 {
            tc-=1;
        } else {
            let tp_count=min(cfg.env_counts.z,16u);
            for(var ti=0u;ti<tp_count;ti+=1u) {
                let src_tp=cfg.teleporters_src[ti];
                let r=src_tp.z;
                if r<=0.0 {continue;}
                let td=p-src_tp.xy;
                if dot(td,td)<=r*r {
                    let is_rand=src_tp.w>0.5;
                    if is_rand {
                        let rx=f32(random(id,b.generation,0x7e1e0001u,ti)>>8u)/16777216.0;
                        let ry=f32(random(id,b.generation,0x7e1e0002u,ti)>>8u)/16777216.0;
                        p=vec2f(rx*cfg.size.x,ry*cfg.size.y);
                    } else {
                        p=wrap(cfg.teleporters_dst[ti].xy);
                    }
                    tc=20;
                    break;
                }
            }
        }
        dna[ext+31u]=bitcast<i32>((bitcast<u32>(fp)&0xffff00ffu)|((u32(tc)&255u)<<8u));
    }
    let obs_count=min(cfg.env_counts.x,16u);
    for(var oi=0u;oi<obs_count;oi+=1u) {
        let ob=cfg.obstacles[oi];
        let closest=clamp(p,ob.xy,ob.zw);
        let diff=p-closest;
        let dist2=dot(diff,diff);
        let rad=max(b.radius,0.1);
        if dist2<rad*rad {
            if dist2>0.000001 {
                let dist=sqrt(dist2);
                let n=diff/dist;
                p=closest+n*rad;
                let vn=dot(v,n);
                if vn<0.0 {v-=n*(1.5*vn);}
            } else {
                // Inside AABB: push out along nearest face
                let dl=abs(p.x-ob.x);
                let dr=abs(ob.z-p.x);
                let dt=abs(p.y-ob.y);
                let db=abs(ob.w-p.y);
                let m=min(min(dl,dr),min(dt,db));
                if m==dl {p.x=ob.x-rad;v.x=-abs(v.x);}
                else if m==dr {p.x=ob.z+rad;v.x=abs(v.x);}
                else if m==dt {p.y=ob.y-rad;v.y=-abs(v.y);}
                else {p.y=ob.w+rad;v.y=abs(v.y);}
            }
            p=wrap(p);
        }
    }
    if !all(abs(p)<vec2f(1000000.)) || !all(abs(v)<vec2f(1000.)) {reject(2u);return;}
    if any(p!=b.position) {count(5u,1u);}
    b.position=p;
    b.velocity=v;
    let aimed=b.heading+f32(clamp(a.aim+extra_aim_jitter,-1256,1256))/200.;
    b.heading=aimed-floor(aimed/TAU)*TAU;
    if mutable_dna_mode() {
        let head=atomicLoad(&control[HEAD]);
        let dst_bank=1u-head;
        copy_slot_dna(head,id,dst_bank,id);
        if traveling() {
            // Splice incoming Virus or Gene Buddy gene directly into target's GPU DNA!
            let gene_msg=atomicLoad(&fine[mailbox_offset(id)+2u]);
            if (gene_msg&0x80000000u)!=0u {
                let donor_id=gene_msg&0xffffu;
                let gidx=(gene_msg>>16u)&0xffu;
                if splice_gene_from_slot(head,donor_id,dst_bank,id,gidx) {
                    if b.mutations<NONE {b.mutations+=1u;}
                    count(8u,1u);
                    let ext=slot_ext_base(dst_bank,id);
                    dna[ext+31u]=dna[ext+31u]|(1<<16);
                }
            }
        }
    }
    bodies[next+id]=b;
    if a.reproduction>0 && b.energy>1 {
        proposal[id].ready=1u;
    }
}

@compute @workgroup_size(64)
fn spawn_late_shots(@builtin(global_invocation_id) invocation:vec3u) {
    let actor=invocation.x;
    if actor>=cfg.capacity || failed() || (cfg.transport.w&8u)==0u {return;}
    let shoot=proposal[actor].shoot;
    let typed=(actuation_mode()&&shoot==1)||(virtual_mode()&&shoot>0&&virtual_sink(packet_kind(shoot)));
    let turbo_special=mutable_dna_mode() && (shoot==-3 || shoot==-5 || shoot==-8);
    if shoot!=-1 && !typed && !turbo_special {return;}
    let old=bodies[source()+actor];
    var moved=bodies[destination()+actor];
    if old.alive==0u || moved.alive==0u || old.generation!=moved.generation {return;}
    let slot=(atomicLoad(&control[TICK])%cfg.transport.y)*cfg.capacity+actor;
    let bank=(1u-atomicLoad(&control[HEAD]))*flight_count();
    if read_flight(bank+slot).phase!=0u {
        if !mutable_dna_mode() {reject(16u);}
        return;
    }
    // Ordinary late source uses updated aim and current body origin, then
    // corrects by subtracting current commanded velocity and adding last
    // actual displacement. In the resident coordinate model prior modeled
    // flight motion stands in for that displacement. No newborn is advanced
    // here; it first appears in the next committed source bank at full age.
    let origin=(moved.position-moved.velocity)+old.velocity;
    var flight=make_energy_launch(actor,moved,origin,old.velocity);
    if turbo_special {
        let head=atomicLoad(&control[HEAD]);
        let ext_src=slot_ext_base(head,actor);
        if shoot==-8 {
            flight.phase=VIRUS_PHASE;
            flight.payload=max(1,dna[ext_src+11u]); // gene index
            flight.power=clamp(dna[slot_ext_base(1u-head,actor)+39u],10,200);
        } else if shoot==-3 {
            flight.phase=VENOM_PHASE;
            flight.power=clamp(dna[ext_src+1u],10,40);
            flight.payload=flight.power;
        } else {
            flight.phase=POISON_PHASE;
            flight.power=clamp(dna[ext_src+2u],10,40);
            flight.payload=flight.power;
        }
        flight_tally(0u,1u);
    } else if typed {
        flight.phase=ACTUATION_PHASE;
        flight.power=select(1,packet_kind(shoot),virtual_mode());
        flight.payload=bitcast<i32>(atomicLoad(&fine[actuation_offset(actor)+2u]));
        let expense=min(moved.energy,i32(cfg.transport.w>>8u));
        moved.energy-=expense;
        actuation_tally(0u,1u);
        actuation_tally(4u,u32(expense));
        // Funding can exhaust the launcher, but the already created real
        // packet remains airborne. No borrowed energy or recipient mint.
        if moved.energy==0 {
            count(11u,u32(moved.food+moved.chloroplasts+moved.slime_tenths));
            count(7u,1u);
            moved.alive=0u;
            moved.food=0;
            moved.chloroplasts=0;
            moved.slime_tenths=0;
            moved.waste=0;
            moved.radius_pad=0u;
            clear_private(actor);
            clear_peer_row(peer_offset(1u-atomicLoad(&control[HEAD]),actor));
            atomicStore(&vacancies[actor],1u);
        }
        bodies[destination()+actor]=moved;
    } else {flight_tally(0u,1u);}
    write_flight(bank+slot,slot,flight);
}

@compute @workgroup_size(64)
fn births(@builtin(global_invocation_id) invocation:vec3u) {
    let id=invocation.x;
    if id>=cfg.capacity || failed(){return;}
    let next=destination();
    var parent=bodies[next+id];
    if private_mode() && parent.alive!=0u && (u32(dna[parent.genome*6u+4u])&512u)!=0u {
        // This stage follows late shot publication. The same-actor body
        // commands reserve actual finite stock; they cannot mint on a cap.
        let offset=private_commands(id);
        let to_body=min(i32(atomicLoad(&fine[offset])),min(parent.energy,320000-parent.food));
        parent.energy-=to_body;
        parent.food+=to_body;
        let to_energy=min(i32(atomicLoad(&fine[offset+1u])),min(parent.food,32000-parent.energy));
        parent.energy+=to_energy;
        parent.food-=to_energy;
        parent.radius=native_radius(parent.food,parent.chloroplasts);
        bodies[next+id]=parent;
    }
    if proposal[id].ready==0u || parent.energy<=1 {return;}
    let first=random(id,parent.generation,0x94d049bbu,0u)%cfg.capacity;
    for (var i=0u;i<cfg.capacity;i+=1u) {
        let child_id=(first+i)%cfg.capacity;
        var took=false;
        loop {
            let r=atomicCompareExchangeWeak(&vacancies[child_id],1u,0u);
            if r.exchanged {took=true;break;}
            if r.old_value!=1u {break;}
        }
        if !took {continue;}
        let prior_generation=bodies[source()+child_id].generation;
        if prior_generation==NONE {reject(8u);return;}
        var child=parent;
        child.generation=prior_generation+1u;
        let percent=clamp(proposal[id].reproduction,1,99);
        child.energy=clamp(parent.energy*percent/100,1,parent.energy-1);
        parent.energy-=child.energy;
        child.food=parent.food*percent/100;
        parent.food-=child.food;
        child.chloroplasts=parent.chloroplasts*percent/100;
        parent.chloroplasts-=child.chloroplasts;
        child.slime_tenths=parent.slime_tenths*percent/100;
        parent.slime_tenths-=child.slime_tenths;
        child.waste=0;
        child.age=0u;
        // Fractional credits have not entered either material account:
        // no cloning them when already-awarded whole units are split.
        child.radius_pad=0u;
        if cfg.native_units_per_device>0. {
            parent.radius=native_radius(parent.food,parent.chloroplasts);
            child.radius=native_radius(child.food,child.chloroplasts);
        }
        child.position=wrap(parent.position+vec2f(cos(parent.heading),sin(parent.heading))*0.6);
        if mutable_dna_mode() {
            let head=atomicLoad(&control[HEAD]);
            let dst_bank=1u-head;
            clear_slot_ext(dst_bank,child_id);
            copy_slot_dna(head,id,dst_bank,child_id);
            if random(child_id,child.generation,0xa341316cu,0u)%1000000u<cfg.mutation_per_million {
                if mutate_slot_dna(dst_bank,child_id,child.generation) {
                    if child.mutations==NONE {reject(8u);return;}
                    child.mutations+=1u;
                    count(8u,1u);
                }
            }
        } else if dna[parent.genome*6u+3u]>=0 &&
            random(child_id,child.generation,0xa341316cu,0u)%1000000u<cfg.mutation_per_million {
            let mutation_step=select(-1,1,random(child_id,child.generation,0xc8013ea4u,1u)%2u==1u);
            let next_allele=clamp(child.allele_delta+mutation_step,-10,10);
            if next_allele!=child.allele_delta {
                if child.mutations==NONE {reject(8u);return;}
                child.allele_delta=next_allele;
                child.mutations+=1u;
                count(8u,1u);
            }
        }
        clear_private(child_id);
        if peer_mode(){clear_peer_row(peer_offset(1u-atomicLoad(&control[HEAD]),child_id));}
        bodies[next+child_id]=child;
        bodies[next+id]=parent;
        count(6u,1u);
        return;
    }
    count(12u,1u);
}

// Exactly one atomic add per group. Only live *post-lifecycle* radii
// contribute. Admission fixes 160*120 and max radius 5.12; 4096 maximum
// live bodies can sum less than 19 million Q20 units (well below u32).
@compute @workgroup_size(64)
fn measure_plant_cover(@builtin(global_invocation_id) invocation:vec3u,
                       @builtin(local_invocation_index) local:u32) {
    let id=invocation.x;
    var matter=0u;
    if id<cfg.capacity && !failed() {
        let b=bodies[destination()+id];
        if b.alive!=0u {
            matter=u32(round(COVER_SCALE * 3.141592654 * b.radius*b.radius / (cfg.size.x*cfg.size.y)));
        }
    }
    plant_area_parts[local]=matter;
    workgroupBarrier();
    for(var stride=32u;stride>0u;stride/=2u){
        if local<stride {plant_area_parts[local]+=plant_area_parts[local+stride];}
        workgroupBarrier();
    }
    if local==0u {atomicAdd(&control[NATIVE_COVER_SCRATCH],plant_area_parts[0]);}
}

fn signed16(encoded:u32)->i32 {return bitcast<i32>(encoded<<16u)>>16u;}
// Carry stores signed unissued Q15, not a source of integer units. Discard
// out-of-bounds credit/debt rather than permitting megastock or overdraft.
fn issue_light(d:i32, prior:i32, amount:i32, upper:i32)->vec2i {
    let requested=d+prior;
    let whole=requested/MATERIAL_SCALE;
    let applied=clamp(whole,-amount,upper-amount);
    let value=amount+applied;
    let residue=requested-applied*MATERIAL_SCALE;
    let blocked=(value==0 && residue<0) || (value==upper && residue>0);
    return vec2i(applied,select(residue,0,blocked));
}

@compute @workgroup_size(64)
fn apply_native_light(@builtin(global_invocation_id) invocation:vec3u){
    let id=invocation.x;
    if id>=cfg.capacity || failed(){return;}
    let offset=destination()+id;
    var b=bodies[offset];
    if b.alive==0u || b.energy<=0 || b.chloroplasts<=0 || dna[b.genome*6u+5u]==0 {return;}
    if mutable_dna_mode() {
        b.energy=clamp(b.energy,1,32000);
        b.food=clamp(b.food,1,320000);
    } else if b.age>1000000u || b.energy>32000 || b.food>320000 {reject(2u);return;}
    // A local habitat provides bonus light. Untouched water retains daylight.
    var bonus_light=0.0;
    let biome_count=min(cfg.env_counts.y,16u);
    for(var bi=0u;bi<biome_count;bi+=1u) {
        let geo=cfg.biomes_geo[bi];
        let kind=u32(round(geo.w));
        if kind==1u || kind==2u {
            let r=geo.z;
            if r>0.0 {
                let d=b.position-geo.xy;
                let d2=dot(d,d);
                if d2<=r*r {
                    let s=clamp(1.0-0.65*sqrt(d2)/r,0.35,1.0);
                    bonus_light+=select(cfg.biomes_param[bi].x,0.75,kind==2u)*s;
                }
            }
        }
    }
    let light_scale=1.0+min(3.0,bonus_light);
    let cover=min(1.,f32(atomicLoad(&control[NATIVE_COVER_SCRATCH]))/COVER_SCALE);
    let available=1.-cover;
    let organelle=f32(b.chloroplasts);
    let self_shade=organelle/32000.;
    let daylight=(((available*available*5.)*(organelle/16000.)-self_shade*self_shade)
        * (f32(cfg.photosynthesis)/3.5)) - f32(min(b.age,1000000u))*organelle/1000000000.;
    let photons=daylight+max(0.,daylight)*(light_scale-1.0);
    let split=f32(cfg.plant_body_permille)/1000.;
    let e=issue_light(i32(round(photons*(1.-split)*f32(MATERIAL_SCALE))),
        signed16(b.radius_pad),b.energy,32000);
    let stock=issue_light(i32(round(photons*split*f32(MATERIAL_SCALE))),
        signed16(b.radius_pad>>16u),b.food,320000);
    b.radius_pad=(bitcast<u32>(e.y)&65535u)|((bitcast<u32>(stock.y)&65535u)<<16u);
    b.energy+=e.x;
    b.food+=stock.x;
    b.radius=native_radius(b.food,b.chloroplasts);
    count(9u,u32(max(0,e.x)+max(0,stock.x)));
    count(11u,u32(-min(0,e.x)-min(0,stock.x)));
    bodies[offset]=b;
}

@compute @workgroup_size(1)
fn commit_tick() {
    if failed(){return;}
    if actuation_mode() {
        for(var i=0u;i<ACTUATION_FIELDS;i+=1u){
            let value=atomicLoad(&control[ACTUATION_SCRATCH+i]);
            if NONE-atomicLoad(&control[ACTUATION_TOTAL+i])<value {reject(8u);return;}
        }
    }
    if virtual_mode(){
        for(var i=0u;i<2u;i+=1u){
            if NONE-atomicLoad(&control[62u+i])<atomicLoad(&fine[virtual_offset(cfg.capacity)+i]){
                reject(8u);return;
            }
        }
    }
    let chloroplast_delta=atomicLoad(&control[CHLOROPLAST_SCRATCH]);
    if NONE-atomicLoad(&control[CHLOROPLAST_MATTER])<chloroplast_delta {
        reject(8u);return;
    }
    for (var i=0u;i<COUNT;i+=1u) {
        if NONE-atomicLoad(&control[i+3u])<atomicLoad(&control[SCRATCH+i]) {
            reject(8u);return;
        }
    }
    for(var i=0u;i<FLIGHT_TALLY_LEN;i+=1u) {
        if NONE-atomicLoad(&control[FLIGHT_DIAG+i])<atomicLoad(&control[SCRATCH+COUNT+3u+i]){
            reject(8u);return;
        }
    }
    for (var i=0u;i<COUNT;i+=1u) {
        atomicAdd(&control[i+3u],atomicLoad(&control[SCRATCH+i]));
    }
    for(var i=0u;i<FLIGHT_TALLY_LEN;i+=1u) {
        atomicAdd(&control[FLIGHT_DIAG+i],atomicLoad(&control[SCRATCH+COUNT+3u+i]));
    }
    if chloroplast_delta!=0u {atomicAdd(&control[CHLOROPLAST_MATTER],chloroplast_delta);}
    atomicStore(&control[16],atomicLoad(&control[SCRATCH+COUNT]));
    atomicStore(&control[17],atomicLoad(&control[SCRATCH+COUNT+1u]));
    atomicStore(&control[18],atomicLoad(&control[SCRATCH+COUNT+2u]));
    if actuation_mode() {
        for(var i=0u;i<ACTUATION_FIELDS;i+=1u){
            atomicAdd(&control[ACTUATION_TOTAL+i],atomicLoad(&control[ACTUATION_SCRATCH+i]));
        }
    }
    if virtual_mode(){
        for(var i=0u;i<2u;i+=1u){
            atomicAdd(&control[62u+i],atomicLoad(&fine[virtual_offset(cfg.capacity)+i]));
        }
    }
    atomicXor(&control[HEAD],1u);
    atomicAdd(&control[TICK],1u);
}
