use std::{
    collections::{BTreeSet, HashMap},
    sync::OnceLock,
};

const LEGACY_SYSVARS: &str = include_str!("db2_sysvars_248.txt");

pub fn sysvar_address(name: &str) -> Option<i32> {
    static SYSVARS: OnceLock<HashMap<String, i32>> = OnceLock::new();
    SYSVARS
        .get_or_init(|| {
            let mut variables = HashMap::new();
            let mut lines = LEGACY_SYSVARS
                .lines()
                .map(str::trim)
                .filter(|line| !line.is_empty());
            while let (Some(name), Some(address)) = (lines.next(), lines.next()) {
                if let Ok(address) = address.parse() {
                    variables.insert(name.to_ascii_lowercase(), address);
                }
            }
            for (name, address) in [
                ("chlr", 920),
                ("mkchlr", 921),
                ("rmchlr", 922),
                ("light", 923),
                ("availability", 923),
                ("sharechlr", 924),
                ("flagella", 930),
                ("flagangle", 931),
                ("flagspread", 932),
                ("flagbeat", 933),
                ("hairs", 934),
                ("hairpull", 935),
                ("dropscent", 936),
                ("smellfood", 937),
                ("smelldanger", 938),
                ("smellturn", 939),
                ("stealsun", 940),
                ("sleep", 941),
                ("harpoon", 942),
                ("harpoondir", 943),
                ("arm", 944),
                ("armdir", 945),
                ("packcount", 946),
                ("nestglue", 947),
                ("bubbles", 948),
                ("sharegene", 949),
                ("glow", 950),
                ("disguise", 951),
            ] {
                variables.insert(name.to_owned(), address);
            }
            variables
        })
        .get(&name.to_ascii_lowercase())
        .copied()
}

pub(crate) fn sysvar_name(address: i32) -> Option<String> {
    static NAMES: OnceLock<HashMap<i32, String>> = OnceLock::new();
    NAMES
        .get_or_init(|| {
            let mut variables = HashMap::new();
            let mut lines = LEGACY_SYSVARS
                .lines()
                .map(str::trim)
                .filter(|line| !line.is_empty());
            while let (Some(name), Some(value)) = (lines.next(), lines.next()) {
                if let Ok(address) = value.parse() {
                    variables
                        .entry(address)
                        .or_insert_with(|| name.to_ascii_lowercase());
                }
            }
            for (name, address) in [
                ("chlr", 920),
                ("mkchlr", 921),
                ("rmchlr", 922),
                ("light", 923),
                ("sharechlr", 924),
                ("flagella", 930),
                ("flagangle", 931),
                ("flagspread", 932),
                ("flagbeat", 933),
                ("hairs", 934),
                ("hairpull", 935),
                ("dropscent", 936),
                ("smellfood", 937),
                ("smelldanger", 938),
                ("smellturn", 939),
                ("stealsun", 940),
                ("sleep", 941),
                ("harpoon", 942),
                ("harpoondir", 943),
                ("arm", 944),
                ("armdir", 945),
                ("packcount", 946),
                ("nestglue", 947),
                ("bubbles", 948),
                ("sharegene", 949),
                ("glow", 950),
                ("disguise", 951),
            ] {
                variables.insert(address, name.to_owned());
            }
            variables
        })
        .get(&address)
        .cloned()
}

pub(crate) fn legacy_display_sysvar_name(address: i32) -> Option<&'static str> {
    static NAMES: OnceLock<HashMap<i32, &'static str>> = OnceLock::new();
    NAMES
        .get_or_init(|| {
            let mut names = HashMap::new();
            let mut entries = LEGACY_SYSVARS.split_whitespace();
            while let (Some(name), Some(address)) = (entries.next(), entries.next()) {
                if let Ok(address) = address.parse() {
                    // SysvarDetok scans to the end, giving the last alias precedence.
                    names.insert(address, name);
                }
            }
            names
        })
        .get(&address)
        .copied()
}

pub(crate) fn canonical_sysvar_addresses() -> &'static BTreeSet<u16> {
    static ADDRESSES: OnceLock<BTreeSet<u16>> = OnceLock::new();
    ADDRESSES.get_or_init(|| {
        let lines: Vec<_> = LEGACY_SYSVARS
            .lines()
            .map(str::trim)
            .filter(|line| !line.is_empty())
            .collect();
        assert_eq!(
            lines.len() % 2,
            0,
            "canonical sysvar catalog has an unmatched line"
        );
        lines
            .chunks_exact(2)
            .map(|entry| {
                entry[1]
                    .parse::<u16>()
                    .unwrap_or_else(|_| panic!("invalid canonical sysvar address for {}", entry[0]))
            })
            .collect()
    })
}
