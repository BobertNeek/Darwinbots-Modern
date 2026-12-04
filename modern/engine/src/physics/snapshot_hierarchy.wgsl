// Device-built 4-ary occupancy/radius hierarchy for admitted default optical geometry.
struct EyeRow { hits: array<u32,9> }
struct Params { count: u32, unused0: u32, unused1: u32, unused2: u32 }
@group(0) @binding(0) var<storage,read> bodies: array<vec4<f32>>;
@group(0) @binding(1) var<storage,read> camera: array<u32>;
@group(0) @binding(2) var<storage,read_write> nodes: array<atomic<u32>>;
@group(0) @binding(3) var<storage,read_write> leaves: array<u32>;
@group(0) @binding(4) var<storage,read_write> eyes: array<EyeRow>;
@group(0) @binding(5) var<storage,read> csr: array<u32>;
@group(0) @binding(6) var<uniform> p: Params;

// 16,000 x 16,000 proof bounds, 64x64 250-unit Morton leaves.
const EDGE = 250.0;
const CELLS = 4096u;
const FIRST_LEAF = 1365u;
const CURSORS = (FIRST_LEAF+CELLS)*3u;
const PI = 3.141592654;
const TAU = 6.283185307;

fn morton(x:u32,y:u32)->u32 {
    var value = 0u;
    for (var j=0u;j<6u;j++) {
        value |= ((x>>j)&1u)<<(2u*j);
        value |= ((y>>j)&1u)<<(2u*j+1u);
    }
    return value;
}
fn index_of(xy:vec2<f32>)->u32 {
    let c = vec2<u32>(clamp(floor(xy / EDGE),vec2<f32>(0.0),vec2<f32>(63.0)));
    return morton(c.x,c.y);
}
@compute @workgroup_size(64)
fn count_nodes(@builtin(global_invocation_id) id:vec3<u32>) {
    let i=csr[6u]+id.x;
    if i>=csr[6u+csr[2u]*csr[3u]] {return;}
    let slot=csr[i];
    var node = FIRST_LEAF+index_of(bodies[slot].xy);
    let r = bitcast<u32>(bodies[slot].z);
    loop {
        atomicAdd(&nodes[node*3u],1u);
        atomicMax(&nodes[node*3u+1u],r);
        atomicMax(&nodes[node*3u+2u],65535u-slot);
        if node==0u {break;}
        node=(node-1u)/4u;
    }
}
@compute @workgroup_size(1)
fn leaf_prefix() {
    // Deliberate baseline; measure if a parallel span scan earns its complexity.
    var cursor=CELLS+1u;
    for(var i=0u;i<CELLS;i++){
        leaves[i]=cursor;
        cursor+=atomicLoad(&nodes[(FIRST_LEAF+i)*3u]);
    }
    leaves[CELLS]=cursor;
}
@compute @workgroup_size(64)
fn leaf_scatter(@builtin(global_invocation_id) id:vec3<u32>) {
    let i=csr[6u]+id.x;
    if i>=csr[6u+csr[2u]*csr[3u]] {return;}
    let slot=csr[i];
    let cell=index_of(bodies[slot].xy);
    let at=leaves[cell]+atomicAdd(&nodes[CURSORS+cell],1u);
    leaves[at]=slot;
}
fn encoded(nd:u32, x:u32, y:u32, level:u32)->u32 {
    return nd | (x<<13u) | (y<<19u) | (level<<25u);
}
fn box_distance(z:u32,xy:vec2<f32>)->f32 {
    let lo=vec2<f32>(f32((z>>13u)&63u),f32((z>>19u)&63u))*EDGE;
    let hi=lo+f32(1u<<(z>>25u))*EDGE;
    let d=max(max(lo-xy,xy-hi),vec2<f32>(0.0));
    return dot(d,d);
}
fn maxdot(v:vec2<f32>,lo:vec2<f32>,hi:vec2<f32>)->f32 {
    return dot(select(lo,hi,v>=vec2<f32>(0.0)),v);
}
@compute @workgroup_size(32)
fn query(@builtin(global_invocation_id) id:vec3<u32>) {
    let me=id.x;
    if me>=p.count{return;}
    let a=bodies[me];
    var wins:array<u32,9>;
    if a.w>=0.0 {
        let heading=bitcast<f32>(camera[me*10u]);
        let range=1440.0*a.w;
        var left:array<vec2<f32>,9>;
        var right:array<vec2<f32>,9>;
        for(var i=0u;i<9u;i++){
            let center=heading+(4.0-f32(i))*(PI/18.0);
            let l=center-PI/36.0;let r=center+PI/36.0;
            left[i]=vec2<f32>(-sin(l),cos(l));
            right[i]=vec2<f32>(sin(r),-cos(r));
        }
        // A DFS needs at most 1+3*6 pending nodes. Pack 6-bit X/Y+level+node into a word.
        var stack:array<u32,19>;
        var top=1u;stack[0]=encoded(0u,0u,0u,6u);
        while top>0u {
            top-=1u;
            let info=stack[top];
            let nd=info&8191u;
            if atomicLoad(&nodes[nd*3u])==0u {continue;}
            let reach=bitcast<f32>(atomicLoad(&nodes[nd*3u+1u]));
            let d2=box_distance(info,a.xy);
            let outer=range+a.z+reach+0.025;
            if d2>outer*outer {continue;}
            let edge=max(0.0,sqrt(d2)-a.z-reach-0.025);
            let intensity=range/(edge+10.0);
            let cap=u32(select(min(32000.0,ceil(intensity*intensity)+1.0),32000.0,edge==0.0));
            let maxkey=(cap<<16u)|atomicLoad(&nodes[nd*3u+2u]);
            let gx=(info>>13u)&63u;let gy=(info>>19u)&63u;let level=info>>25u;
            let width=1u<<level;
            // Enclosing AABB of center boxes expanded by the max target radius.
            // Its angular cone contains native atan(radius/distance) silhouettes.
            let lo=vec2<f32>(f32(gx)*EDGE-a.x-reach,a.y-f32(gy+width)*EDGE-reach);
            let hi=vec2<f32>(f32(gx+width)*EDGE-a.x+reach,a.y-f32(gy)*EDGE+reach);
            var keep=false;
            for(var i=0u;i<9u;i++){
                if maxkey>wins[i] && maxdot(left[i],lo,hi)>=-0.025 && maxdot(right[i],lo,hi)>=-0.025 {
                    keep=true;
                    break;
                }
            }
            if !keep {continue;}
            if level>0u {
                // Cheap nearest-child-first quadrant order. Reverse pushes so
                // the nearest child is visited first; exactness doesn't depend on order.
                let half=width>>1u;
                let qx=u32(a.x>=f32(gx+half)*EDGE);
                let qy=u32(a.y>=f32(gy+half)*EDGE);
                let q=qx+2u*qy;
                for(var i=4u;i>0u;i--){
                    let c=q^(i-1u);
                    let child=4u*nd+1u+c;
                    if atomicLoad(&nodes[child*3u])>0u {
                        stack[top]=encoded(child,gx+(c&1u)*half,gy+(c>>1u)*half,level-1u);
                        top+=1u;
                    }
                }
                continue;
            }
            let cell=nd-FIRST_LEAF;
            for(var ix=leaves[cell];ix<leaves[cell+1u];ix++){
                let other=leaves[ix];
                if other==me {continue;}
                let b=bodies[other];
                let d=b.xy-a.xy;
                let center2=dot(d,d);
                let lim=range+a.z+b.z;
                if center2>lim*lim { continue; }
                let center=sqrt(center2);
                let edge2=max(0.0,center-a.z-b.z);
                if edge2>range{continue;}
                var low_eye=0;
                var high_eye=8;
                if center>0.0{
                    let phase=atan2(-d.y,d.x)-heading;
                    let relative=phase-TAU*floor((phase+PI)/TAU);
                    let angle_index=4.0-relative*(18.0/PI);
                    let half_span=0.5+atan(b.z/center)*(18.0/PI);
                    low_eye=max(0,i32(ceil(angle_index-half_span)));
                    high_eye=min(8,i32(floor(angle_index+half_span)));
                }
                let frac=range/(edge2+10.0);
                let value=u32(round(min(32000.0,select(frac*frac,32000.0,edge2==0.0))));
                if value>0u{
                    let k=(value<<16u)|(65535u-other);
                    for(var j=low_eye;j<=high_eye;j++){wins[j]=max(wins[j],k);}
                }
            }
        }
    }
    eyes[me].hits=wins;
}
