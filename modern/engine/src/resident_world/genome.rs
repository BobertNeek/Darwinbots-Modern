use super::{ResidentGenome, reject};
use crate::{EngineError, TokenClass, dna_tokens::block_token, sysvar_address};

const STRIDE: usize = 6;
pub(super) fn compile(genomes: &[ResidentGenome]) -> Result<Vec<i32>, EngineError> {
    compile_profile(genomes, false, false, false, false, false)
}

pub(super) fn compile_fixed_ports(genomes: &[ResidentGenome]) -> Result<Vec<i32>, EngineError> {
    compile_profile(genomes, true, false, false, false, false)
}

pub(super) fn compile_private_vm(genomes: &[ResidentGenome]) -> Result<Vec<i32>, EngineError> {
    compile_profile(genomes, true, true, false, false, false)
}
pub(super) fn compile_peer_ports(genomes: &[ResidentGenome]) -> Result<Vec<i32>, EngineError> {
    compile_profile(genomes, true, true, true, false, false)
}
pub(super) fn compile_actuation_shots(genomes: &[ResidentGenome]) -> Result<Vec<i32>, EngineError> {
    compile_profile(genomes, true, true, true, true, false)
}
pub(super) fn compile_virtual_shots(genomes: &[ResidentGenome]) -> Result<Vec<i32>, EngineError> {
    compile_profile(genomes, true, true, true, true, true)
}
pub(super) fn virtual_sink(k: i32) -> bool {
    matches!(k, 1 | 2 | 4 | 340 | -8) || (40..=99).contains(&k)
}
fn normalized_positive(k: i32) -> i32 {
    let address = k % 1000;
    if address == 0 { -8 } else { address }
}
const SHOT_TASTES: [&str; 4] = ["shup", "shdn", "shdx", "shsx"];
pub(super) const PEER_WRITE: i32 = 1 << 10;
pub(super) const PEER_READ: i32 = 1 << 11;
pub(super) const TOUCH_READ: i32 = 1 << 12;
const PEER_SENSES: [&str; 6] = ["in1", "hit", "hitup", "hitdn", "hitdx", "hitsx"];
const MATERIAL_ACTIONS: [&str; 2] = ["strbody", "fdbody"];
const LIMIT: i32 = 1_000_000;
type Interval = (i32, i32);
fn bound(n: i64) -> i32 {
    n.clamp(-i64::from(LIMIT), i64::from(LIMIT)) as i32
}
fn local(a: i32) -> bool {
    (40..=99).contains(&a)
}
fn binary_range(a: Interval, b: Interval, op: i32) -> Interval {
    let (a0, a1, b0, b1) = (
        i64::from(a.0),
        i64::from(a.1),
        i64::from(b.0),
        i64::from(b.1),
    );
    match op {
        7 => (bound(a0 + b0), bound(a1 + b1)),
        19 => (bound(a0 - b1), bound(a1 - b0)),
        20 => {
            let v = [a0 * b0, a0 * b1, a1 * b0, a1 * b1];
            (
                bound(*v.iter().min().unwrap()),
                bound(*v.iter().max().unwrap()),
            )
        }
        _ => (-LIMIT, LIMIT),
    }
}
const LEGACY_READS: [&str; 10] = [
    "eye5", "refeye", "myeye", "refvelup", "refveldx", "nrg", "chlr", "light", "waste", "robage",
];
const SIDE_READS: [&str; 4] = ["eye1", "eye4", "eye6", "eye9"];
const EXTRA_READS: [&str; 19] = [
    "body",
    "shell",
    "venom",
    "poison",
    "paralyzed",
    "poisoned",
    "numties",
    "tiepres",
    "multi",
    "vtimer",
    "flagella",
    "smellfood",
    "smelldanger",
    "smellturn",
    "packcount",
    "sleep",
    "hairs",
    "bubbles",
    "glow",
];
const LEGACY_ACTIONS: [&str; 7] = ["up", "dx", "aimdx", "shoot", "repro", "mkchlr", "mkslime"];
const NEW_ACTIONS: [&str; 2] = ["dn", "aimsx"];
const TURBO_EXTRA_ACTIONS: [&str; 28] = [
    "sx",
    "mkshell",
    "mkvenom",
    "mkpoison",
    "tie",
    "deltie",
    "tielen",
    "sharenrg",
    "mkvirus",
    "vshoot",
    "flagella",
    "flagangle",
    "flagspread",
    "flagbeat",
    "hairs",
    "hairpull",
    "dropscent",
    "stealsun",
    "sleep",
    "harpoon",
    "harpoondir",
    "arm",
    "armdir",
    "nestglue",
    "bubbles",
    "sharegene",
    "glow",
    "disguise",
];

/// Forgiving compiler for arbitrary live-game DB2 genomes running in GPU Turbo Mode.
/// Never rejects a genome; unsupported reads lower to literal 0, unsupported stores
/// lower to a safe stack-balanced no-op (op 27), and programs longer than 192 blocks
/// are truncated cleanly with a terminating `end`.
pub(crate) fn compile_single_forgiving(dna: &crate::LegacyDna) -> Vec<i32> {
    let mut row = vec![0i32; super::MUTABLE_DNA_STRIDE];
    let eye_count = i32::from(dna.occurrence_census_248()[7]);
    let mut code: Vec<(i32, i32)> = Vec::with_capacity(super::MUTABLE_DNA_MAX_BLOCKS);
    let mut ints: usize = 0;
    let mut bools: usize = 0;
    let mut phase: u8 = 0;
    let max_body = super::MUTABLE_DNA_MAX_BLOCKS - 1;

    for &block in dna.blocks() {
        if code.len() >= max_body {
            break;
        }
        match block.class {
            TokenClass::Number if phase != 0 => {
                if ints < 16 {
                    code.push((1, block.value.clamp(-32_000, 32_000)));
                    ints += 1;
                }
            }
            TokenClass::Dereference if phase != 0 => {
                if ints < 16 {
                    let read_idx = LEGACY_READS
                        .iter()
                        .position(|s| sysvar_address(s) == Some(block.value))
                        .or_else(|| {
                            SIDE_READS
                                .iter()
                                .position(|s| sysvar_address(s) == Some(block.value))
                                .map(|i| LEGACY_READS.len() + i)
                        })
                        .or_else(|| {
                            EXTRA_READS
                                .iter()
                                .position(|s| sysvar_address(s) == Some(block.value))
                                .map(|i| LEGACY_READS.len() + SIDE_READS.len() + i)
                        });
                    if let Some(idx) = read_idx {
                        code.push((2, idx as i32));
                    } else {
                        code.push((1, 0));
                    }
                    ints += 1;
                }
            }
            _ => match block_token(block) {
                Some("cond") => {
                    phase = 1;
                    ints = 0;
                    bools = 0;
                    code.push((3, 0));
                }
                Some("start") => {
                    phase = 2;
                    ints = 0;
                    bools = 0;
                    code.push((4, 0));
                }
                Some("else") if phase == 2 => {
                    ints = 0;
                    bools = 0;
                    code.push((30, 0));
                }
                Some("stop") => {
                    phase = 0;
                    ints = 0;
                    bools = 0;
                    code.push((5, 0));
                }
                Some("end") => {
                    break;
                }
                Some("add") if phase != 0 && ints >= 2 => {
                    ints -= 1;
                    code.push((7, 0));
                }
                Some("sub") if phase != 0 && ints >= 2 => {
                    ints -= 1;
                    code.push((19, 0));
                }
                Some("mult") if phase != 0 && ints >= 2 => {
                    ints -= 1;
                    code.push((20, 0));
                }
                Some("div") if phase != 0 && ints >= 2 => {
                    ints -= 1;
                    code.push((15, 0));
                }
                Some("rnd") if phase != 0 && ints >= 1 => {
                    code.push((8, 0));
                }
                Some("<") if phase == 1 && ints >= 2 && bools < 16 => {
                    ints -= 2;
                    bools += 1;
                    code.push((14, 0));
                }
                Some(">") if phase == 1 && ints >= 2 && bools < 16 => {
                    ints -= 2;
                    bools += 1;
                    code.push((9, 0));
                }
                Some("=") if phase == 1 && ints >= 2 && bools < 16 => {
                    ints -= 2;
                    bools += 1;
                    code.push((10, 0));
                }
                Some("!=") if phase == 1 && ints >= 2 && bools < 16 => {
                    ints -= 2;
                    bools += 1;
                    code.push((11, 0));
                }
                Some("or") if phase == 1 && bools >= 2 => {
                    bools -= 1;
                    code.push((12, 0));
                }
                Some("and") if phase == 1 && bools >= 2 => {
                    bools -= 1;
                    code.push((25, 0));
                }
                Some("not") if phase == 1 && bools >= 1 => {
                    code.push((29, 0));
                }
                Some("store") if phase == 2 && ints >= 2 => {
                    let prev_addr = code
                        .last()
                        .and_then(|&(op, arg)| (op == 1).then_some(arg));
                    let action = prev_addr.and_then(|addr| {
                        LEGACY_ACTIONS
                            .iter()
                            .position(|s| sysvar_address(s) == Some(addr))
                            .or_else(|| {
                                NEW_ACTIONS
                                    .iter()
                                    .position(|s| sysvar_address(s) == Some(addr))
                                    .map(|i| LEGACY_ACTIONS.len() + i)
                            })
                            .or_else(|| {
                                MATERIAL_ACTIONS
                                    .iter()
                                    .position(|s| sysvar_address(s) == Some(addr))
                                    .map(|i| LEGACY_ACTIONS.len() + NEW_ACTIONS.len() + i)
                            })
                            .or_else(|| {
                                TURBO_EXTRA_ACTIONS
                                    .iter()
                                    .position(|s| sysvar_address(s) == Some(addr))
                                    .map(|i| 13 + i)
                            })
                            .or_else(|| (sysvar_address("fixlen") == Some(addr)).then_some(19))
                    });
                    ints -= 2;
                    if let Some(index) = action {
                        code.push((13, index as i32));
                    } else {
                        code.push((27, 0));
                    }
                }
                Some("inc" | "dec" | "drop") if phase != 0 && ints >= 1 => {
                    ints -= 1;
                    code.push((28, 0));
                }
                _ => {}
            },
        }
    }

    code.push((6, 0));
    let count = code.len().min(super::MUTABLE_DNA_MAX_BLOCKS);
    row[0] = count as i32;
    row[1] = eye_count;
    for (i, &(op, arg)) in code.iter().take(count).enumerate() {
        row[2 + i * 2] = op;
        row[2 + i * 2 + 1] = arg;
    }
    row
}

pub(crate) fn compile_turbo_forgiving(genomes: &[ResidentGenome]) -> Vec<i32> {
    let mut table = vec![0; STRIDE * genomes.len()];
    let mut code = Vec::new();
    for (id, g) in genomes.iter().enumerate() {
        let row = compile_single_forgiving(&g.dna);
        let blocks = row[0] as usize;
        let head = id * STRIDE;
        table[head] = (STRIDE * genomes.len() + code.len()) as i32;
        table[head + 1] = blocks as i32;
        table[head + 2] = row[1];
        table[head + 3] = -1;
        table[head + 4] = 15; // enable peripheral side eyes in GPU Turbo Mode
        table[head + 5] = i32::from(g.autotroph);
        code.extend_from_slice(&row[2..2 + blocks * 2]);
    }
    table.extend(code);
    table
}

fn compile_profile(
    genomes: &[ResidentGenome],
    fixed_ports: bool,
    private: bool,
    peer: bool,
    actuation: bool,
    virtual_mode: bool,
) -> Result<Vec<i32>, EngineError> {
    let mut table = vec![0; STRIDE * genomes.len()];
    let mut code = Vec::new();
    for (id, g) in genomes.iter().enumerate() {
        if !g.dna.compatibility_warnings().is_empty() {
            return Err(reject("genome has unsupported source or sysvars"));
        }
        let blocks = g.dna.blocks();
        if blocks.len() > 192 {
            return Err(reject(
                "resident subset accepts at most 192 native blocks per genome",
            ));
        }
        let head = id * STRIDE;
        table[head] = (STRIDE * genomes.len() + code.len()) as i32;
        table[head + 1] = blocks.len() as i32;
        table[head + 2] = i32::from(g.dna.occurrence_census_248()[7]);
        table[head + 3] = -1; // mutant operand index, not an opcode
        table[head + 5] = i32::from(g.autotroph);
        let mut eye_mask = 0;
        let mut has_local = false;
        let mut has_body = false;
        let mut peer_mask = 0;
        let mut has_info = false;
        let mut has_feeding_shot = false;
        let mut has_shootval = false;
        let mut ranges: Vec<Interval> = Vec::new();
        let mut ints = 0;
        let mut bools = 0;
        let mut phase = 0;
        let mut done = false;
        for (pc, &block) in blocks.iter().enumerate() {
            if done {
                return Err(reject("tokens after native end"));
            }
            let (op, arg) = match block.class {
                TokenClass::Number if (-32000..=32000).contains(&block.value) && phase != 0 => {
                    ints += 1;
                    (1, block.value)
                }
                TokenClass::Dereference if private && phase != 0 && local(block.value) => {
                    ints += 1;
                    has_local = true;
                    (16, block.value)
                }
                TokenClass::Dereference
                    if private
                        && phase != 0
                        && ["up", "dn", "dx", "aimdx", "aimsx"]
                            .iter()
                            .any(|x| sysvar_address(x) == Some(block.value)) =>
                {
                    ints += 1;
                    (24, block.value)
                }
                TokenClass::Dereference
                    if peer && phase != 0 && sysvar_address("out1") == Some(block.value) =>
                {
                    ints += 1;
                    (26, 6)
                }
                TokenClass::Dereference
                    if peer
                        && phase != 0
                        && PEER_SENSES
                            .iter()
                            .any(|s| sysvar_address(s) == Some(block.value)) =>
                {
                    let index = PEER_SENSES
                        .iter()
                        .position(|s| sysvar_address(s) == Some(block.value))
                        .unwrap();
                    peer_mask |= if index == 0 { PEER_READ } else { TOUCH_READ };
                    ints += 1;
                    (26, index as i32)
                }
                TokenClass::Dereference
                    if virtual_mode
                        && phase != 0
                        && SHOT_TASTES
                            .iter()
                            .any(|s| sysvar_address(s) == Some(block.value)) =>
                {
                    let index = SHOT_TASTES
                        .iter()
                        .position(|s| sysvar_address(s) == Some(block.value))
                        .unwrap();
                    ints += 1;
                    (26, 7 + index as i32)
                }
                TokenClass::Dereference if phase != 0 => {
                    let central = LEGACY_READS
                        .iter()
                        .position(|s| sysvar_address(s) == Some(block.value));
                    let peripheral = if fixed_ports {
                        SIDE_READS
                            .iter()
                            .position(|s| sysvar_address(s) == Some(block.value))
                    } else {
                        None
                    };
                    let index = if let Some(k) = central {
                        k
                    } else if let Some(k) = peripheral {
                        eye_mask |= 1 << k;
                        LEGACY_READS.len() + k
                    } else {
                        return Err(reject(format!(
                            "unsupported resident read address {}",
                            block.value
                        )));
                    };
                    ints += 1;
                    (2, index as i32)
                }
                _ => match block_token(block) {
                    Some("cond") if phase == 0 => {
                        phase = 1;
                        ints = 0;
                        bools = 0;
                        (3, 0)
                    }
                    Some("start") if phase == 0 || phase == 1 => {
                        phase = 2;
                        ints = 0;
                        bools = 0;
                        (4, 0)
                    }
                    Some("stop") if phase == 2 => {
                        phase = 0;
                        ints = 0;
                        bools = 0;
                        (5, 0)
                    }
                    Some("end") if phase == 0 => {
                        done = true;
                        (6, 0)
                    }
                    Some("add") if phase != 0 && ints >= 2 => {
                        ints -= 1;
                        (7, 0)
                    }
                    Some("rnd") if phase != 0 && ints >= 1 => (8, 0),
                    Some("sub") if private && phase != 0 && ints >= 2 => {
                        ints -= 1;
                        (19, 0)
                    }
                    Some("mult") if private && phase != 0 && ints >= 2 => {
                        ints -= 1;
                        (20, 0)
                    }
                    Some("and") if private && phase == 1 && bools >= 2 => {
                        bools -= 1;
                        (25, 0)
                    }
                    Some("inc" | "dec") if private && phase == 2 && ints >= 1 => {
                        let &(lo, hi) = ranges.last().unwrap();
                        if !local(lo) || !local(hi) {
                            return Err(reject(format!(
                                "private modifier address not certified at block {pc}"
                            )));
                        }
                        has_local = true;
                        ints -= 1;
                        (
                            18,
                            if block_token(block) == Some("inc") {
                                1
                            } else {
                                -1
                            },
                        )
                    }
                    Some("div") if phase != 0 && ints >= 2 => {
                        ints -= 1;
                        (15, 0)
                    }
                    Some("<") if phase == 1 && ints >= 2 => {
                        ints -= 2;
                        bools += 1;
                        (14, 0)
                    }
                    Some(">") if phase == 1 && ints >= 2 => {
                        ints -= 2;
                        bools += 1;
                        (9, 0)
                    }
                    Some("=") if phase == 1 && ints >= 2 => {
                        ints -= 2;
                        bools += 1;
                        (10, 0)
                    }
                    Some("!=") if phase == 1 && ints >= 2 => {
                        ints -= 2;
                        bools += 1;
                        (11, 0)
                    }
                    Some("or") if phase == 1 && bools >= 2 => {
                        bools -= 1;
                        (12, 0)
                    }
                    Some("store")
                        if phase == 2
                            && ints >= 2
                            && private
                            && ranges
                                .last()
                                .is_some_and(|&(lo, hi)| local(lo) && local(hi)) =>
                    {
                        has_local = true;
                        ints -= 2;
                        (17, 0)
                    }
                    Some("store") if phase == 2 && ints >= 2 => {
                        let address = blocks[pc - 1];
                        let index = if address.class == TokenClass::Number {
                            LEGACY_ACTIONS
                                .iter()
                                .position(|s| sysvar_address(s) == Some(address.value))
                                .or_else(|| {
                                    if fixed_ports {
                                        NEW_ACTIONS
                                            .iter()
                                            .position(|s| sysvar_address(s) == Some(address.value))
                                            .map(|i| LEGACY_ACTIONS.len() + i)
                                    } else {
                                        None
                                    }
                                })
                        } else {
                            None
                        };
                        let index = index.or_else(|| {
                            if !private || address.class != TokenClass::Number {
                                return None;
                            }
                            MATERIAL_ACTIONS
                                .iter()
                                .position(|a| sysvar_address(a) == Some(address.value))
                                .map(|i| LEGACY_ACTIONS.len() + NEW_ACTIONS.len() + i)
                        });
                        let index = index.or_else(|| {
                            (peer
                                && address.class == TokenClass::Number
                                && sysvar_address("out1") == Some(address.value))
                            .then_some(11)
                        });
                        let index = index.or_else(|| {
                            (actuation
                                && address.class == TokenClass::Number
                                && sysvar_address("shootval") == Some(address.value))
                            .then_some(12)
                        });
                        let Some(index) = index else {
                            return Err(reject(format!(
                                "unsupported resident store at block {pc}; static supported effect address required"
                            )));
                        };
                        // New profile never enters the device with a possible
                        // unimplemented projectile kind, even in a dormant gene.
                        if fixed_ports && index == 3 {
                            match blocks
                                .get(pc.saturating_sub(2))
                                .filter(|v| pc >= 2 && v.class == TokenClass::Number)
                                .map(|v| v.value)
                            {
                                Some(0) => {}
                                Some(-1) => has_feeding_shot = true,
                                Some(k)
                                    if k > 0
                                        && virtual_mode
                                        && virtual_sink(normalized_positive(k)) =>
                                {
                                    has_info = true
                                }
                                Some(1) if actuation => has_info = true,
                                _ => {
                                    return Err(reject(if actuation {
                                        "actuation shots support only static 1 (.up), -1 feeding and 0 idle"
                                    } else {
                                        "fixed native ports support only static -1 feeding and 0 idle shots"
                                    }));
                                }
                            }
                        }
                        if index == 12 {
                            has_shootval = true;
                        }
                        // The sole dynamic chemistry expression admitted here
                        // is the real stock nrg/nonzero-positive-literal pattern.
                        if fixed_ports && [5, 6].contains(&index) {
                            let nonnegative = pc >= 2
                                && blocks[pc - 2].class == TokenClass::Number
                                && blocks[pc - 2].value >= 0;
                            let stock_div = pc >= 4
                                && block_token(blocks[pc - 2]) == Some("div")
                                && blocks[pc - 3].class == TokenClass::Number
                                && blocks[pc - 3].value > 0
                                && blocks[pc - 4].class == TokenClass::Dereference
                                && Some(blocks[pc - 4].value) == sysvar_address("nrg");
                            if !(nonnegative || stock_div) {
                                return Err(reject(
                                    "fixed native ports cannot certify this material action as nonnegative",
                                ));
                            }
                        }
                        if matches!(index, 9 | 10) {
                            has_body = true;
                        }
                        if index == 11 {
                            peer_mask |= PEER_WRITE;
                        }
                        ints -= 2;
                        (13, index as i32)
                    }
                    _ => {
                        return Err(reject(format!(
                            "unsupported/invalid native block {pc}: {block:?}"
                        )));
                    }
                },
            };
            if ints > 16 || bools > 16 {
                return Err(reject("resident genome stack exceeds supported bound"));
            }
            if private {
                match op {
                    1 => ranges.push((arg, arg)),
                    2 | 24 => ranges.push((-LIMIT, LIMIT)),
                    26 => ranges.push(if (1..=5).contains(&arg) {
                        (0, 1)
                    } else {
                        (-32000, 32000)
                    }),
                    16 => ranges.push((-32000, 32000)),
                    3 | 4 | 5 => ranges.clear(),
                    7 | 15 | 19 | 20 => {
                        let b = ranges.pop().unwrap();
                        let a = ranges.pop().unwrap();
                        ranges.push(binary_range(a, b, op));
                    }
                    8 => {
                        let v = ranges.last_mut().unwrap();
                        *v = (0, v.0.abs().max(v.1.abs()));
                    }
                    9 | 10 | 11 | 13 | 14 | 17 => {
                        ranges.pop();
                        ranges.pop();
                    }
                    18 => {
                        ranges.pop();
                    }
                    _ => {}
                }
                debug_assert_eq!(ranges.len(), ints);
            }
            if op == 1 && !private && table[head + 3] < 0 && block.value >= 15 && block.value <= 150
            {
                // Only a bounded numeric 'add' or constant reproduce amount can
                // mutate. Neither instruction pointers nor sysvar addresses do.
                let movable = blocks
                    .get(pc + 1)
                    .is_some_and(|&b| block_token(b) == Some("add"));
                let reproducible = blocks.get(pc + 1).is_some_and(|b| {
                    b.class == TokenClass::Number && sysvar_address("repro") == Some(b.value)
                }) && blocks
                    .get(pc + 2)
                    .is_some_and(|&b| block_token(b) == Some("store"));
                if movable || reproducible {
                    table[head + 3] = pc as i32;
                    table[head + 4] = block.value;
                }
            }
            code.extend([op, arg]);
        }
        if actuation && has_shootval && (!has_info || has_feeding_shot) {
            return Err(reject(
                "shootval is scoped to actuation-only emitters; mixed feeding weights are unsupported",
            ));
        }
        if fixed_ports {
            // Word 4 is not used by the shader's bounded allele mechanism.
            // Keep prior encoded bytes unchanged outside this opt-in profile.
            table[head + 4] = eye_mask
                | peer_mask
                | if has_local { 1 << 8 } else { 0 }
                | if has_body { 1 << 9 } else { 0 };
        }
        if !done {
            return Err(reject("native genome has no supported end"));
        }
    }
    table.extend(code);
    Ok(table)
}

pub(crate) fn format_bytecode(row: &[i32]) -> String {
    if row.len() < 2 {
        return String::new();
    }
    let blocks = (row[0].max(0) as usize).min((row.len() - 2) / 2);
    let mut out = String::new();
    let mut i = 0;
    while i < blocks {
        let op = row[2 + i * 2];
        let arg = row[2 + i * 2 + 1];
        // Skip the compiled address literal immediately preceding a direct store.
        if op == 1 && i + 1 < blocks && row[2 + (i + 1) * 2] == 13 {
            i += 1;
            continue;
        }
        // Skip safe no-op pops inserted for unsupported stores/inc/dec.
        if op == 27 {
            out.push_str("drop drop\n");
            i += 1;
            continue;
        }
        if op == 28 {
            out.push_str("drop\n");
            i += 1;
            continue;
        }
        let token = match op {
            1 => arg.to_string(),
            2 => {
                let name = LEGACY_READS
                    .get(arg as usize)
                    .copied()
                    .or_else(|| SIDE_READS.get((arg as usize).saturating_sub(LEGACY_READS.len())).copied())
                    .or_else(|| {
                        EXTRA_READS
                            .get((arg as usize).saturating_sub(LEGACY_READS.len() + SIDE_READS.len()))
                            .copied()
                    })
                    .unwrap_or("eye5");
                format!("*.{name}")
            }
            3 => "cond".to_string(),
            4 => "start".to_string(),
            5 => "stop".to_string(),
            6 => "end".to_string(),
            7 => "add".to_string(),
            8 => "rnd".to_string(),
            9 => ">".to_string(),
            10 => "=".to_string(),
            11 => "!=".to_string(),
            12 => "or".to_string(),
            13 => {
                let name = LEGACY_ACTIONS
                    .get(arg as usize)
                    .copied()
                    .or_else(|| NEW_ACTIONS.get((arg as usize).saturating_sub(LEGACY_ACTIONS.len())).copied())
                    .or_else(|| MATERIAL_ACTIONS.get((arg as usize).saturating_sub(LEGACY_ACTIONS.len() + NEW_ACTIONS.len())).copied())
                    .or_else(|| TURBO_EXTRA_ACTIONS.get((arg as usize).saturating_sub(13)).copied())
                    .unwrap_or("up");
                format!(".{name} store")
            }
            14 => "<".to_string(),
            15 => "div".to_string(),
            16 => format!("*{arg}"),
            17 => "store".to_string(),
            18 => if arg >= 0 { "inc".to_string() } else { "dec".to_string() },
            19 => "sub".to_string(),
            20 => "mult".to_string(),
            24 => format!("*{arg}"),
            25 => "and".to_string(),
            26 => PEER_SENSES
                .get(arg as usize)
                .map(|s| format!("*.{s}"))
                .unwrap_or_else(|| "*.out1".to_string()),
            29 => "not".to_string(),
            30 => "else".to_string(),
            _ => "0".to_string(),
        };
        if matches!(op, 3 | 4 | 5 | 6 | 30) && !out.is_empty() && !out.ends_with('\n') {
            out.push('\n');
        }
        out.push_str(&token);
        if matches!(op, 3 | 4 | 5 | 6 | 13 | 17 | 18 | 30) {
            out.push('\n');
        } else {
            out.push(' ');
        }
        i += 1;
    }
    out.trim_end().to_string()
}
