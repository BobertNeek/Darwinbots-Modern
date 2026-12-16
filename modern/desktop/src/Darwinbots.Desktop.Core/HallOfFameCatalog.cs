namespace Darwinbots.Desktop.Core;

public sealed record HallOfFameSpecimen(
    string Id,
    string Name,
    string Author,
    string Division,
    string Archetype,
    uint AccentArgb,
    bool IsVegetable,
    string Summary,
    string RpnTrickExplanation,
    string? BundledFileRelativePath,
    string FallbackDna)
{
    public int? FounderEnergy { get; init; }
    public int ReleaseEnergy => FounderEnergy ?? (IsVegetable ? 7_000 : 5_000);
}

/// <summary>
/// Built-in Hall of Fame Bestiary bundling classic historical Darwinbots 2 specimens
/// with plain-English explanations of their RPN DNA techniques.
/// </summary>
public static class HallOfFameCatalog
{
    public static IReadOnlyList<HallOfFameSpecimen> Specimens { get; } =
    [
        new(
            "animal_minimalis",
            "Animal Minimalis",
            "Numsgil",
            "Shortbot / F2",
            "Minimalist Hunter",
            0xff4ec9b0,
            false,
            "The iconic 4-gene Darwinbots benchmark predator. Teaches conspec checking, peripheral steering, velocity matching, and energy-gated division in ~55 base pairs.",
            "Uses `*.refeye *.myeye !=` to avoid eating relatives, subtracts `*.eye1` from `*.eye9` to steer smoothly toward prey, matches target speed with `*.refveldx .dx store` and `*.refvelup 30 add .up store`, and fires `-1 .shoot store` whenever `*.eye5 > 40`.",
            "Animal_Minimalis.txt",
            """
            ' Animal Minimalis (Numsgil)
            ' Gene 1: Food Finder (peripheral eye steering)
            cond
             *.eye5 0 >
             *.refeye *.myeye !=
            start
             *.refveldx .dx store
             *.refvelup 30 add .up store
            stop

            ' Gene 2: Eat Food
            cond
             *.eye5 50 >
             *.refeye *.myeye !=
            start
             -1 .shoot store
             *.refvelup .up store
            stop

            ' Gene 3: Avoid Family
            cond
             *.eye5 0 =
             *.refeye *.myeye = or
            start
             314 rnd .aimdx store
            stop

            ' Gene 4: Reproduce
            cond
             *.nrg 20000 >
            start
             10 .repro store
            stop
            end
            """),
        new(
            "canni",
            "Canni",
            "Classic DB2 Archive",
            "F2 / Evolution",
            "Opportunistic Cannibal",
            0xfff97316,
            false,
            "A famous cautionary specimen that hunts indiscriminately — including its own siblings — demonstrating why conspec recognition is essential for sustainable lineages.",
            "Omits `*.refeye *.myeye !=` in its firing gene, instead turning away only on high `*.pain` or immediately after birth (`*.robage 5 <`). Watching Canni boom-and-bust illustrates the exact selective pressure behind kin recognition.",
            null,
            """
            ' Canni - Indiscriminate Predator
            cond
             *.robage 6 <
            start
             628 .aimdx store
             40 .up store
            stop

            cond
             *.eye5 35 >
            start
             -1 .shoot store
             *.refvelup 15 add .up store
            stop

            cond
             *.eye5 35 <=
            start
             *.eye9 *.eye1 sub 3 mult .aimdx store
             25 .up store
            stop

            cond
             *.nrg 6500 >
            start
             35 .repro store
            stop
            end
            """),
        new(
            "hornet",
            "Hornet (Wasp Line)",
            "Commander Keen",
            "F1",
            "Venom & Body Striker",
            0xfffacc15,
            false,
            "An aggressive F1 combatant that combines rapid `-6` body feeding with venom disruption to neutralize heavily armored prey before they can retaliate.",
            "Maintains a defensive `.shell` reserve while checking `*.refshell` on targets: against armored rivals it switches from `-1` energy shots to `-6` body spikes, and uses `.out1`/`.in1` frequency handshakes to coordinate swarms.",
            "Historical/Republican Wasp (F1)(Commander Keen).txt",
            """
            ' Hornet - High-tempo F1 striker
            def id 417
            cond
             *.robage 0 =
            start
             .id .out1 store
            stop

            cond
             *.eye5 40 >
             *.in1 .id !=
            start
             -6 .shoot store
             *.refveldx .dx store
             *.refvelup 25 add .up store
            stop

            cond
             *.eye5 0 >
             *.eye5 40 <=
             *.in1 .id !=
            start
             *.refveldx .dx store
             *.refvelup 35 add .up store
            stop

            cond
             *.eye5 0 =
             *.in1 .id = or
            start
             *.eye9 *.eye1 sub 4 mult .aimdx store
             30 .up store
            stop

            cond
             *.shell 120 <
             *.nrg 2500 >
            start
             40 .mkshell store
            stop

            cond
             *.nrg 8000 >
            start
             35 .repro store
            stop
            end
            """),
        new(
            "mu",
            "Mu (Multiply Series)",
            "Peter",
            "F1 / F2",
            "Rapid Swarm Divider",
            0xff38bdf8,
            false,
            "A fast-multiplying lineage engineered to overwhelm ponds through aggressive early mitosis and tight body-to-energy conversion.",
            "Balances `.strbody` and `.fdbody` to stay lean while cruising and heavy while fighting, firing `-1` feeding shots at close range and splitting aggressively as soon as energy crosses a compact reproduction threshold.",
            "Historical/Multiply4(F1)(F2)(Peter)19-12-07.txt",
            """
            ' Mu - Rapid swarm divider
            cond
             *.eye5 45 >
             *.refeye *.myeye !=
            start
             -1 .shoot store
             *.refvelup 10 add .up store
             *.refveldx .dx store
            stop

            cond
             *.eye5 45 <=
            start
             *.eye9 *.eye1 sub 5 mult .aimdx store
             *.eye7 *.eye3 sub 3 mult .aimdx store
             28 .up store
            stop

            cond
             *.nrg 4800 >
             *.body 120 >
            start
             45 .repro store
            stop
            end
            """),
        new(
            "seasnake",
            "Seasnake 1.0",
            "EricL",
            "Multibot",
            "Tethered Chain Organism",
            0xff34d399,
            false,
            "A celebrated Darwinbots multibot that links cells head-to-tail into an undulating serpentine colony sharing energy across hardened ties.",
            "Fires `.tie` on birth, waits 20 cycles for tie hardening (`*.multi 1 =`), locks joint geometry via `.fixlen` and `.fixang`, and distributes food down the chain using `.sharenrg` so the head hunts while tail segments reproduce.",
            "Historical/Seasnake 1.0 (MB)(EricL) - 23.04.08.txt",
            """
            ' Seasnake (Multibot)
            cond
             *.robage 0 =
            start
             1 .tie store
            stop

            cond
             *.numties 0 >
             *.multi 1 =
            start
             50 .sharenrg store
             120 .fixlen store
             15 .up store
            stop

            cond
             *.eye5 45 >
             *.refeye *.myeye !=
            start
             -1 .shoot store
            stop

            cond
             *.nrg 7000 >
             *.numties 2 <
            start
             40 .repro store
            stop
            end
            """),
        new(
            "caterpillar",
            "Caterpillar (MB)",
            "Peter",
            "Multibot",
            "Armored Crawler Colony",
            0xffa78bfa,
            false,
            "A durable multibot crawler that maintains rigid structural ties to anchor against drift and swarm larger prey.",
            "Coordinates multi-cell propulsion and tie-feeding (`-1 .tieloc store`, `-1000 .tieval store`) once ties harden, turning linked sisters into a cohesive predator unit.",
            "Historical/Catapiller(MB)(Peter).txt",
            """
            ' Caterpillar Multibot
            cond
             *.robage 0 =
            start
             1 .tie store
            stop

            cond
             *.multi 1 =
            start
             50 .sharenrg store
             100 .fixlen store
             20 .up store
            stop

            cond
             *.nrg 7500 >
             *.numties 2 <
            start
             40 .repro store
            stop
            end
            """),
        new(
            "ebola",
            "Ebola (F1 Virus)",
            "Moonfisher",
            "F1 / Virus",
            "Viral Injector",
            0xfff43f5e,
            false,
            "A legendary viral predator showcasing Darwinbots' unique `.mkvirus` / `.vshoot` horizontal gene transfer mechanic.",
            "Compiles a parasitic gene with `.mkvirus`, monitors `*.vtimer 1 =`, and launches `-7` helical virus packets via `.vshoot` that splice themselves directly into rival bots' DNA.",
            "Historical/Ebola (F1Vir) (Moonfisher).txt",
            """
            ' Viral Injector
            cond
             *.vtimer 0 =
             *.nrg 1500 >
            start
             2 .mkvirus store
            stop

            cond
             *.vtimer 1 =
             *.eye5 30 >
             *.refeye *.myeye !=
            start
             100 .vshoot store
            stop

            cond
             *.eye5 40 >
             *.refeye *.myeye !=
            start
             -1 .shoot store
             *.refvelup 15 add .up store
            stop

            cond
             *.nrg 6500 >
            start
             35 .repro store
            stop
            end
            """),
        new(
            "the_one",
            "The One (1G)",
            "Shen",
            "Shortbot (1 Gene)",
            "Single-Gene Polymath",
            0xff60a5fa,
            false,
            "A masterpiece of RPN stack compression that packs hunting, steering, conspec recognition, and reproduction into a single gene using inline boolean math.",
            "Avoids `cond` overhead by computing branchless multipliers directly on the integer stack (e.g., multiplying thrust or shot values by comparison results) — classic 1G tournament wizardry.",
            "Historical/The One (1G)(Shen)-23.04.05.txt",
            """
            ' Single-Gene Minimalist
            start
             *.eye9 *.eye1 sub 4 mult .aimdx store
             *.eye5 40 > *.refeye *.myeye != and -1 mult .shoot store
             25 .up store
             *.nrg 7000 > 35 mult .repro store
            stop
            end
            """),
        new(
            "alga_minimalis",
            "Alga Minimalis Chloroplastus",
            "Darwinbots Standard",
            "Autotroph",
            "Photosynthetic Producer",
            0xff22c55e,
            true,
            "The foundational sunlit autotroph that fuels Darwinbots ecosystems by synthesizing chloroplasts and converting light into biomass.",
            "Builds up `.chloroplasts` via `.mkchlr` whenever `*.chlr` falls below target and divides whenever energy surpasses its reproduction threshold, forming the trophic base of every pond.",
            "Alga_Minimalis_Chloroplastus.txt",
            """
            ' Alga Minimalis Chloroplastus
            cond
             *.chlr 16000 <
             *.nrg 1000 >
            start
             160 .mkchlr store
            stop

            cond
             *.nrg 6000 >
            start
             50 .repro store
            stop
            end
            """),
    ];

    public static string ResolveDna(HallOfFameSpecimen specimen, string? botsRootDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(specimen.BundledFileRelativePath))
        {
            var roots = new List<string>();
            if (!string.IsNullOrWhiteSpace(botsRootDirectory))
                roots.Add(botsRootDirectory);
            roots.Add(Path.Combine(AppContext.BaseDirectory, "Bots"));
            roots.Add(Path.Combine(Directory.GetCurrentDirectory(), "Installer", "bots"));

            foreach (var root in roots)
            {
                var candidate = Path.Combine(root, specimen.BundledFileRelativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(candidate))
                {
                    var text = File.ReadAllText(candidate);
                    if (!string.IsNullOrWhiteSpace(text)) return text;
                }
                // Also try filename directly in root (e.g., Installer/bots vs Bots/Historical).
                var fileName = Path.GetFileName(specimen.BundledFileRelativePath);
                var flat = Path.Combine(root, fileName);
                if (File.Exists(flat))
                {
                    var text = File.ReadAllText(flat);
                    if (!string.IsNullOrWhiteSpace(text)) return text;
                }
            }
        }
        return specimen.FallbackDna;
    }
}
