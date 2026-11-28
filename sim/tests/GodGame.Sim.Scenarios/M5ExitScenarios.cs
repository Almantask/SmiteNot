using System.Buffers.Binary;
using System.Globalization;
using GodGame.Sim.Hosting;
using GodGame.Sim.Rules;

namespace GodGame.Sim.Scenarios;

/// <summary>
/// S2's M5 exit scenarios (spec S2 section 17) covering the M5 exit criteria on the m5-* maps and grey-box setups:
/// thin file vs dense column on a bridge and on 120 mm fixed ice; rotted bridge failing only under the bulk of the
/// army; lightning-triggered herd stampede with exact landing-spread preview matching live (and rain control);
/// cavalry charge trampling and launching braced vs open-order blocks without chaining; and drovers clearing a herd
/// off the road vs the polite queue without them.
/// </summary>
[TestFixture, Category("Slow")]
public class M5ExitScenarios
{
    private static readonly string Root = RepoFiles.FindRoot(
        TestContext.CurrentContext.TestDirectory
    );

    private static Ruleset Rules() => RepoFiles.LoadRepoRules(Root);

    private static double X(GodGame.Sim.Math.FixVec2 p) => p.X.Raw / 65536.0;

    private static double Y(GodGame.Sim.Math.FixVec2 p) => p.Y.Raw / 65536.0;

    private static Battle LoadRepo(string map, string planFile, Func<string, string>? edit = null)
    {
        var rules = Rules();
        var data = RepoFiles.LoadRepoMap(Root, map);
        string json = File.ReadAllText(Path.Combine(Root, "data", "plans", planFile));
        return new Battle(
            rules,
            data,
            BattlePlan.Load(edit == null ? json : edit(json), data, rules),
            seed: 1
        );
    }

    private static MapData GorgeMap(
        int columns = 320,
        int rows = 134,
        int gorgeFrom = 150,
        int gorgeTo = 166,
        int attackerZoneMm = 110_000
    )
    {
        string json = string.Format(
            CultureInfo.InvariantCulture,
            "{{\"version\":0,\"id\":\"gorge\",\"widthMm\":{0},\"depthMm\":{1},\"cellSizeMm\":1500,\"deployment\":["
                + "{{\"side\":\"attacker\",\"minXMm\":0,\"minYMm\":0,\"maxXMm\":{2},\"maxYMm\":{1}}},"
                + "{{\"side\":\"defender\",\"minXMm\":{3},\"minYMm\":0,\"maxXMm\":{0},\"maxYMm\":{1}}}]}}",
            columns * 1_500,
            rows * 1_500,
            attackerZoneMm,
            columns * 1_500 - 110_000
        );
        var heights = new byte[columns * rows * 4];
        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < columns; x++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(
                    heights.AsSpan((y * columns + x) * 4),
                    x >= gorgeFrom && x <= gorgeTo ? -6_000 : 0
                );
            }
        }
        return MapData.Load(json, heights);
    }

    private static MapData IceMap(int columns = 320, int rows = 134, int thicknessMm = 120)
    {
        // A 60 m wide frozen pond across columns 140..180 (x = 210..270 m), funnelled between steep banks north and
        // south of rows 60..73 (y = 90..111 m, 21 m wide) so a dense close-order column compresses onto the ice while
        // an open-order thin file crosses lightly.
        string json = string.Format(
            CultureInfo.InvariantCulture,
            "{{\"version\":0,\"id\":\"ice-pond\",\"widthMm\":{0},\"depthMm\":{1},\"cellSizeMm\":1500,\"deployment\":["
                + "{{\"side\":\"attacker\",\"minXMm\":0,\"minYMm\":0,\"maxXMm\":110000,\"maxYMm\":{1}}},"
                + "{{\"side\":\"defender\",\"minXMm\":{2},\"minYMm\":0,\"maxXMm\":{0},\"maxYMm\":{1}}}],"
                + "\"frozenPonds\":[{{\"minXMm\":210000,\"minYMm\":90000,\"maxXMm\":270000,\"maxYMm\":111000,\"thicknessMm\":{3}}}]}}",
            columns * 1_500,
            rows * 1_500,
            columns * 1_500 - 110_000,
            thicknessMm
        );
        var heights = new byte[columns * rows * 4];
        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < columns; x++)
            {
                bool bank = x >= 140 && x < 180 && (y < 60 || y >= 74);
                BinaryPrimitives.WriteInt32LittleEndian(
                    heights.AsSpan((y * columns + x) * 4),
                    bank ? 6_000 : 0
                );
            }
        }
        return MapData.Load(json, heights);
    }

    private static string Regiment(
        string id,
        string side,
        string type,
        int soldiers,
        int x,
        int y,
        int facing = 0,
        string extra = ""
    ) =>
        string.Format(
            CultureInfo.InvariantCulture,
            "{{\"id\":\"{0}\",\"side\":\"{1}\",\"unitType\":\"{2}\",\"soldiers\":{3},\"xMm\":{4},\"yMm\":{5},\"facingCentiDegrees\":{6}{7}}}",
            id,
            side,
            type,
            soldiers,
            x,
            y,
            facing,
            extra
        );

    [Test]
    public void Decision_2026_10_09_ThePreviewShowsWhereSoldiersWillLand_LightningStampedesAHerdIntoAColumn_AndThePreviewMatchesLive()
    {
        // S2 17: a 60-animal herd grazing ~44 m beside a dry grove; Lightning on the grove at the tick that puts the
        // run across the middle of the marching column. Target: >= 50 launched, <= 15% of hit soldiers die, every
        // launch traces to the stampede (no chaining), the Timeline preview's landing spread matches the live battle
        // cell-for-cell (including after a keyframe edit), and Rain beforehand wets the grove so no fire or stampede.
        var rules = Rules();
        var map = RepoFiles.LoadRepoMap(Root, "m5-stampede");
        string planJson = File.ReadAllText(Path.Combine(Root, "data", "plans", "m5-stampede.json"));
        var plan = BattlePlan.Load(planJson, map, rules);
        const int runSeconds = 175;
        int totalTicks = runSeconds * SimConstants.TicksPerSecond;

        // 1. Live battle run.
        var liveBattle = new Battle(rules, map, plan, seed: 1);
        var liveSim = liveBattle.Start(new ThreadedRunner(4));
        liveSim.Step(totalTicks);
        var world = liveSim.World;

        Assert.That(
            world.Casts!.Status[0],
            Is.EqualTo(CastStatus.Fired),
            "Lightning passed the 100 m range rule"
        );
        var events = world.Causes!.Events.ToList();
        int stampedeIdx = events.FindIndex(e => e.Kind == CauseKind.HerdStampeded);
        Assert.That(stampedeIdx, Is.GreaterThanOrEqualTo(0), "the herd stampeded");
        Assert.That(
            events.Any(e => e.Kind == CauseKind.FireStarted),
            Is.True,
            "the dry grove ignited"
        );
        int stampedeSource = rules.Launches.Source("stampede")!.Index;
        var launched = events.Where(e => e.Kind == CauseKind.SoldierLaunched).ToList();
        int landed = events.Count(e => e.Kind == CauseKind.SoldierLanded);
        int trampledDeaths = events.Count(e => e.Kind == CauseKind.SoldierTrampled);
        int hitDead = world.Counters.Killed;
        TestContext.Out.WriteLine(
            $"stampede: launched {launched.Count}, landed {landed}, trampled deaths {trampledDeaths}, total killed {hitDead}"
        );
        Assert.That(launched.Count, Is.GreaterThanOrEqualTo(50), "at least 50 soldiers launched");
        Assert.That(
            launched.All(e =>
                Ballistics.SourceIndexOf(e.Detail) == stampedeSource && e.Cause == stampedeIdx
            ),
            Is.True,
            "every launch comes from the stampede: landings never chain"
        );
        Assert.That(
            hitDead * 100,
            Is.LessThanOrEqualTo(launched.Count * 15),
            "at most 15% of hit soldiers die"
        );

        // 2. Preview via Timeline: start with the cast 10 s earlier, run through a keyframe, then move it to the
        // target tick (exercising keyframe rebase + re-simulation) and compare LandingSpread cell-for-cell with live.
        string earlierJson = planJson.Replace("\"tick\": 2600", "\"tick\": 2400");
        var earlierPlan = BattlePlan.Load(earlierJson, map, rules);
        var timeline = new Timeline(
            new Battle(rules, map, earlierPlan, seed: 1),
            new ThreadedRunner(4),
            new KeyframeStore(32 * 1024 * 1024)
        );
        timeline.AdvanceTo(2500);
        timeline.Edit(plan);
        timeline.AdvanceTo(totalTicks);
        var liveSpread = LandingSpread.FromLog(
            world.Causes,
            map.Columns,
            map.CellSizeMm,
            rules.Launches.PreviewCellMm
        );
        var previewSpread = LandingSpread.FromLog(
            timeline.Simulation.World.Causes!,
            map.Columns,
            map.CellSizeMm,
            rules.Launches.PreviewCellMm
        );
        Assert.That(liveSpread, Is.Not.Empty);
        Assert.That(previewSpread.Count, Is.EqualTo(liveSpread.Count), "same launch sources");
        for (int s = 0; s < liveSpread.Count; s++)
        {
            Assert.That(previewSpread[s].Source, Is.EqualTo(liveSpread[s].Source));
            Assert.That(previewSpread[s].Cells.Count, Is.EqualTo(liveSpread[s].Cells.Count));
            for (int c = 0; c < liveSpread[s].Cells.Count; c++)
            {
                var a = liveSpread[s].Cells[c];
                var b = previewSpread[s].Cells[c];
                Assert.That(
                    (b.X, b.Y, b.Stunned, b.Lethal),
                    Is.EqualTo((a.X, a.Y, a.Stunned, a.Lethal)),
                    $"landing cell {c} matches live exactly"
                );
            }
        }

        // 3. Control: Rain over the grove beforehand wets the fuel so Lightning fells a tree without igniting or
        // starting a stampede.
        string rainCast =
            "{\"id\":\"rain\",\"power\":\"rain\",\"tick\":1200,\"xMm\":240000,\"yMm\":220000,\"radiusMm\":40000},";
        int castsPos = planJson.IndexOf("\"casts\": [", StringComparison.Ordinal);
        string wetJson = planJson.Insert(castsPos + "\"casts\": [".Length, rainCast);
        var wetBattle = new Battle(rules, map, BattlePlan.Load(wetJson, map, rules), seed: 1);
        var wetSim = wetBattle.Start(new ThreadedRunner(4));
        wetSim.Step(totalTicks);
        var wetEvents = wetSim.World.Causes!.Events;
        Assert.That(wetSim.World.Casts!.Status[0], Is.EqualTo(CastStatus.Fired), "Rain fired");
        Assert.That(wetSim.World.Casts!.Status[1], Is.EqualTo(CastStatus.Fired), "Lightning fired");
        Assert.That(
            wetEvents.Any(e => e.Kind == CauseKind.TreeFelled),
            Is.True,
            "the tree still fell"
        );
        Assert.That(
            wetEvents.Any(e => e.Kind == CauseKind.FireStarted),
            Is.False,
            "wet fuel did not ignite"
        );
        Assert.That(
            wetEvents.Any(e => e.Kind == CauseKind.HerdStampeded),
            Is.False,
            "no fire means no stampede"
        );
    }

    [Test]
    public void Decision_2026_10_08_PowersCanKillThroughConsequences_AThinFileCrossesABridge_ADenseColumnBreaksIt()
    {
        // S2 17: a thin open-order file crosses a bridge with peak load < 700‰ (no warning) and 0 failures; a dense
        // close-order column queueing onto the same bridge drives it through creak, crack and sag to failure.
        // We test on a 3 m × 28.5 m footbridge (150 kg/m²: foot only, where a single open-order file stays quiet and
        // a dense 1,600-infantry jam breaks a segment through every strain stage).
        var map = GorgeMap();
        var rules = Rules();
        const string bridge =
            "{\"id\":\"b\",\"piece\":\"footbridge\",\"points\":[[223500,100750],[252000,100750]],\"widthMm\":3000}";

        // (a) Thin open-order file: 200 infantry in open order.
        string thinPlan =
            "{\"version\":0,\"map\":\"gorge\",\"army\":["
            + Regiment("r0", "attacker", "infantry", 200, 95_000, 100_000, 0, ",\"order\":\"open\"")
            + "],\"terrain\":["
            + bridge
            + "],\"casts\":[]}";
        var thinBattle = new Battle(rules, map, BattlePlan.Load(thinPlan, map, rules), seed: 1);
        var thinSim = thinBattle.Start(new ThreadedRunner(4));
        var thinWorld = thinSim.World;
        int thinPeak = 0;
        for (int s = 0; s < 300; s++)
        {
            thinSim.Step(SimConstants.TicksPerSecond);
            for (int seg = 0; seg < thinWorld.Structures!.Count; seg++)
            {
                thinPeak = System.Math.Max(thinPeak, thinWorld.Structures.LoadPermille[seg]);
            }
        }
        int thinAcross = Enumerable
            .Range(0, thinWorld.Units.HighWater)
            .Count(u => thinWorld.Units.IsAlive(u) && X(thinWorld.Position[u]) > 252);
        TestContext.Out.WriteLine(
            $"thin file on bridge: peak {thinPeak}‰, failed {thinWorld.Counters.SegmentsFailed}, across {thinAcross}/200"
        );
        Assert.That(
            thinWorld.Counters.SegmentsFailed,
            Is.Zero,
            "thin file does not break the bridge"
        );
        Assert.That(thinPeak, Is.LessThan(700), "no strain warning under the thin file");
        Assert.That(thinAcross, Is.EqualTo(200), "everyone crosses");

        // (b) Dense column: 10 regiments of 200 close-order infantry (2,000 total) converging on the bridge.
        var denseRegs = Enumerable
            .Range(0, 10)
            .Select(i =>
                Regiment(
                    "r" + i,
                    "attacker",
                    "infantry",
                    200,
                    95_000 - (i / 5) * 20_000,
                    30_000 + (i % 5) * 35_000
                )
            );
        string densePlan =
            "{\"version\":0,\"map\":\"gorge\",\"army\":["
            + string.Join(",", denseRegs)
            + "],\"terrain\":["
            + bridge
            + "],\"casts\":[]}";
        var denseBattle = new Battle(rules, map, BattlePlan.Load(densePlan, map, rules), seed: 1);
        var denseSim = denseBattle.Start(new ThreadedRunner(4));
        var denseWorld = denseSim.World;
        bool sawCreak = false;
        bool sawCrack = false;
        bool sawSag = false;
        int firstFailTick = -1;
        for (int tick = 0; tick < 300 * SimConstants.TicksPerSecond && firstFailTick < 0; tick += 4)
        {
            denseSim.Step(4);
            var st = denseWorld.Structures!;
            for (int seg = 0; seg < st.Count; seg++)
            {
                if (st.Stage[seg] >= StrainStage.Creak)
                {
                    sawCreak = true;
                }
                if (st.Stage[seg] >= StrainStage.Crack)
                {
                    sawCrack = true;
                }
                if (st.Stage[seg] >= StrainStage.Sag)
                {
                    sawSag = true;
                }
            }
            if (denseWorld.Counters.SegmentsFailed > 0)
            {
                firstFailTick = denseSim.Tick;
            }
        }
        TestContext.Out.WriteLine(
            $"dense column on bridge: failed at {firstFailTick / 20.0:F1} s (creak={sawCreak}, crack={sawCrack}, sag={sawSag}), failed={denseWorld.Counters.SegmentsFailed}, launched={denseWorld.Causes!.Events.Count(e => e.Kind == CauseKind.SoldierLaunched)}"
        );
        Assert.That(firstFailTick, Is.GreaterThan(0), "dense column breaks a bridge segment");
        Assert.That(sawCreak, Is.True, "creak warning before collapse");
        Assert.That(sawCrack, Is.True, "crack warning before collapse");
        Assert.That(sawSag, Is.True, "sag warning before collapse");
    }

    [Test]
    public void Decision_2026_10_08_WeakIceBreaksUnderCrowds_ThinFileCrosses120mmIce_DenseColumnBreaksAndSpreadsShortOfOpenOrder()
    {
        // S2 17: a frozen pond 120 mm thick, 60 m across, on the route.
        // (a) An open-order thin file crosses cleanly with zero breaks.
        // (b) A dense close-order column breaks a patch, the breaks spread through the dense column (neighbour loss
        // 150‰), and stop short of an open-order regiment trailing behind it.
        var map = IceMap(thicknessMm: 120);
        var rules = Rules();

        // (a) Thin file (open order): 200 infantry.
        string thinPlan =
            "{\"version\":0,\"map\":\"ice-pond\",\"army\":["
            + Regiment("r0", "attacker", "infantry", 200, 95_000, 100_000, 0, ",\"order\":\"open\"")
            + "],\"terrain\":[],\"casts\":[]}";
        var thinBattle = new Battle(rules, map, BattlePlan.Load(thinPlan, map, rules), seed: 1);
        var thinSim = thinBattle.Start(new ThreadedRunner(4));
        thinSim.Step(240 * SimConstants.TicksPerSecond);
        int thinAcross = Enumerable
            .Range(0, thinSim.World.Units.HighWater)
            .Count(u => thinSim.World.Units.IsAlive(u) && X(thinSim.World.Position[u]) > 270);
        TestContext.Out.WriteLine(
            $"thin file on 120 mm ice: broken {thinSim.World.Counters.SegmentsFailed}, across {thinAcross}/200"
        );
        Assert.That(
            thinSim.World.Counters.SegmentsFailed,
            Is.Zero,
            "open-order file crosses 120 mm ice safely"
        );
        Assert.That(thinAcross, Is.EqualTo(200), "all 200 crossed");

        // (b) Dense column of 6 close-order infantry regiments (1,200 soldiers converging on the 21 m frozen corridor)
        // plus 1 open-order infantry regiment trailing far behind them.
        string densePlan =
            "{\"version\":0,\"map\":\"ice-pond\",\"army\":["
            + string.Join(
                ",",
                Regiment("c0", "attacker", "infantry", 200, 102_000, 75_000),
                Regiment("c1", "attacker", "infantry", 200, 102_000, 100_000),
                Regiment("c2", "attacker", "infantry", 200, 102_000, 125_000),
                Regiment("c3", "attacker", "infantry", 200, 82_000, 75_000),
                Regiment("c4", "attacker", "infantry", 200, 82_000, 100_000),
                Regiment("c5", "attacker", "infantry", 200, 82_000, 125_000),
                Regiment(
                    "o_trail",
                    "attacker",
                    "infantry",
                    200,
                    12_000,
                    100_000,
                    0,
                    ",\"order\":\"open\""
                )
            )
            + "],\"terrain\":[],\"casts\":[]}";
        var denseBattle = new Battle(rules, map, BattlePlan.Load(densePlan, map, rules), seed: 1);
        var denseSim = denseBattle.Start(new ThreadedRunner(4));
        var world = denseSim.World;
        int trailRegiment = 6; // plan ids in ordinal order: c0..c5, o_trail
        denseSim.Step(340 * SimConstants.TicksPerSecond);
        int trailAlive = world.RegimentAlive[trailRegiment];
        int trailAcross = Enumerable
            .Range(0, world.Units.HighWater)
            .Count(u =>
                world.Units.IsAlive(u)
                && world.UnitRegiment[u] == trailRegiment
                && X(world.Position[u]) > 270
            );
        int trailSwept = world.Causes!.Events.Count(e =>
            e.Kind == CauseKind.RegimentSwept && e.Subject == trailRegiment
        );
        TestContext.Out.WriteLine(
            $"dense column on 120 mm ice: broken {world.Counters.SegmentsFailed}, swept {world.Counters.Swept}, trail alive {trailAlive}/200 across {trailAcross} sweptEvents {trailSwept}"
        );
        Assert.That(
            world.Counters.SegmentsFailed,
            Is.GreaterThanOrEqualTo(2),
            "dense column breaks ice and spreads to neighbour patches"
        );
        Assert.That(
            world.Counters.Swept,
            Is.GreaterThan(0),
            "soldiers in the dense column go into the holes"
        );
        Assert.That(
            trailSwept,
            Is.Zero,
            "breaks stop short of the open-order regiment trailing behind"
        );
        Assert.That(trailAcross, Is.GreaterThan(180), "the open-order regiment crosses safely");
    }

    [Test]
    public void Decision_2026_10_08_PowersCanKillThroughConsequences_ARottedBridgeFailsOnlyUnderTheBulkOfTheArmy()
    {
        // S2 17: wooden bridge 4.5 m × 28.5 m with Rot before arrival; 6 regiments of 200 infantry.
        // Target: the first regiment crosses with peak load < 850‰; a segment fails only once 3 or more regiments are
        // on or bunched at the span; with no Rot, the same army crosses with 0 failures.
        var map = GorgeMap(
            columns: 420,
            rows: 134,
            gorgeFrom: 230,
            gorgeTo: 246,
            attackerZoneMm: 225_000
        );
        var rules = Rules();
        const string bridge =
            "{\"id\":\"b\",\"piece\":\"wooden-bridge\",\"points\":[[343500,100750],[372000,100750]],\"widthMm\":4500}";
        // Give the vanguard (r0) a ~170 m lead so it finishes crossing the rotted span before the bulk (r1..r5)
        // arrives and jams at the bridge mouth.
        var army = new List<string>
        {
            Regiment("r0", "attacker", "infantry", 200, 210_000, 100_000),
            Regiment("r1", "attacker", "infantry", 200, 48_000, 68_000),
            Regiment("r2", "attacker", "infantry", 200, 48_000, 100_000),
            Regiment("r3", "attacker", "infantry", 200, 48_000, 132_000),
            Regiment("r4", "attacker", "infantry", 200, 24_000, 84_000),
            Regiment("r5", "attacker", "infantry", 200, 24_000, 116_000),
        };
        string BuildPlan(bool rot) =>
            "{\"version\":0,\"map\":\"gorge\",\"army\":["
            + string.Join(",", army)
            + "],\"terrain\":["
            + bridge
            + "],\"casts\":["
            + (
                rot
                    ? "{\"id\":\"rot\",\"power\":\"rot\",\"tick\":20,\"xMm\":357750,\"yMm\":100750,\"radiusMm\":15000}"
                    : ""
            )
            + "]}";

        // 1. Rotted bridge.
        var rotBattle = new Battle(
            rules,
            map,
            BattlePlan.Load(BuildPlan(true), map, rules),
            seed: 1
        );
        var rotSim = rotBattle.Start(new ThreadedRunner(4));
        var world = rotSim.World;
        int vanguardPeak = 0;
        bool vanguardCrossed = false;
        int regimentsAtFail = 0;
        int failTick = -1;
        for (int tick = 0; tick < 600 * SimConstants.TicksPerSecond && failTick < 0; tick += 4)
        {
            rotSim.Step(4);
            // Count how many regiments have any living soldier past x >= 315 m (on or bunched at the span).
            int nearSpan = 0;
            bool r0AllAcross = true;
            for (int r = 0; r < 6; r++)
            {
                bool anyNear = false;
                for (int u = 0; u < world.Units.HighWater; u++)
                {
                    if (!world.Units.IsAlive(u) || world.UnitRegiment[u] != r)
                    {
                        continue;
                    }
                    double ux = X(world.Position[u]);
                    if (ux >= 315)
                    {
                        anyNear = true;
                    }
                    if (r == 0 && ux <= 372)
                    {
                        r0AllAcross = false;
                    }
                }
                if (anyNear)
                {
                    nearSpan++;
                }
            }
            if (!vanguardCrossed)
            {
                for (int s = 0; s < world.Structures!.Count; s++)
                {
                    vanguardPeak = System.Math.Max(vanguardPeak, world.Structures.LoadPermille[s]);
                }
                if (r0AllAcross)
                {
                    vanguardCrossed = true;
                }
            }
            if (world.Counters.SegmentsFailed > 0)
            {
                failTick = rotSim.Tick;
                regimentsAtFail = nearSpan;
            }
        }
        TestContext.Out.WriteLine(
            $"rotted bridge: vanguardCrossed={vanguardCrossed} (peak {vanguardPeak}‰), failed at {failTick / 20.0:F1} s with {regimentsAtFail} regiments at/past span"
        );
        Assert.That(vanguardCrossed, Is.True, "the first regiment crosses before the bridge fails");
        Assert.That(vanguardPeak, Is.LessThan(850), "first regiment stays under 850‰");
        Assert.That(failTick, Is.GreaterThan(0), "a segment fails under the bulk");
        Assert.That(
            regimentsAtFail,
            Is.GreaterThanOrEqualTo(3),
            "fails only once 3 or more regiments are on or bunched at the span"
        );

        // 2. Control: no Rot -> the same 6 regiments cross with zero failures.
        var soundBattle = new Battle(
            rules,
            map,
            BattlePlan.Load(BuildPlan(false), map, rules),
            seed: 1
        );
        var soundSim = soundBattle.Start(new ThreadedRunner(4));
        soundSim.Step(700 * SimConstants.TicksPerSecond);
        int soundAcross = Enumerable
            .Range(0, soundSim.World.Units.HighWater)
            .Count(u => soundSim.World.Units.IsAlive(u) && X(soundSim.World.Position[u]) > 372);
        TestContext.Out.WriteLine(
            $"sound bridge control: failed={soundSim.World.Counters.SegmentsFailed}, across={soundAcross}/1200"
        );
        Assert.That(
            soundSim.World.Counters.SegmentsFailed,
            Is.Zero,
            "sound bridge carries all six regiments"
        );
        Assert.That(soundAcross, Is.GreaterThan(1150), "the army crosses");
    }

    [Test]
    public void Decision_2026_11_15_CloseOrderInfantryHoldAndBrace_ChargeOnM5ChargeMap_NeverChainsAndBracedHalvesLaunches()
    {
        // S2 17 on data/maps/m5-charge: a cavalry regiment of 60 charging a close-order (braced) vs an open-order
        // (unbraced) infantry block. Launches and tramples happen; no launch ever comes from a landing (checked
        // across every event); the braced block suffers fewer launches and hurts the riders.
        var rules = Rules();
        var map = RepoFiles.LoadRepoMap(Root, "m5-charge");
        int chargeSource = rules.Launches.Source("charge")!.Index;

        (int Launched, int Trampled, int RiderDmg) Run(string defenderExtra)
        {
            string plan =
                "{\"version\":0,\"map\":\"m5-charge\",\"army\":["
                + Regiment("cav", "attacker", "cavalry", 60, 75_000, 120_000, 0)
                + ","
                + Regiment(
                    "inf",
                    "defender",
                    "infantry",
                    200,
                    345_000,
                    120_000,
                    18_000,
                    defenderExtra
                )
                + "],\"terrain\":[],\"casts\":[]}";
            var battle = new Battle(rules, map, BattlePlan.Load(plan, map, rules), seed: 1);
            var sim = battle.Start(new ThreadedRunner(4));
            var world = sim.World;
            int riderHealthBefore = -1;
            int contactTick = -1;
            int riderDmg = 0;
            for (int tick = 0; tick < 120 * SimConstants.TicksPerSecond; tick++)
            {
                int hp = 0;
                for (int u = 0; u < world.Units.HighWater; u++)
                {
                    if (world.Units.IsAlive(u) && world.UnitRegiment[u] == 0)
                    {
                        hp += world.Health[u];
                    }
                }
                sim.Step();
                if (contactTick < 0)
                {
                    for (int u = 0; u < world.Units.HighWater; u++)
                    {
                        if (
                            world.Units.IsAlive(u)
                            && world.UnitRegiment[u] == 0
                            && (world.Flags[u] & UnitFlags.Charged) != 0
                        )
                        {
                            contactTick = tick;
                            riderHealthBefore = hp;
                            break;
                        }
                    }
                }
                if (contactTick >= 0 && tick == contactTick + 10)
                {
                    riderDmg = riderHealthBefore - hp;
                }
            }
            var events = world.Causes!.Events.ToList();
            var chargeEvents = events
                .Select((e, i) => (e, i))
                .Where(p => p.e.Kind == CauseKind.ChargeStarted)
                .Select(p => p.i)
                .ToHashSet();
            var launched = events.Where(e => e.Kind == CauseKind.SoldierLaunched).ToList();
            Assert.That(
                launched.All(e =>
                    Ballistics.SourceIndexOf(e.Detail) == chargeSource
                    && chargeEvents.Contains(e.Cause)
                ),
                Is.True,
                "every launch comes from a charge contact: never chains"
            );
            int trampled = events.Count(e => e.Kind == CauseKind.SoldierTrampled);
            return (launched.Count, trampled, riderDmg);
        }

        var braced = Run("");
        var open = Run(",\"order\":\"open\"");
        TestContext.Out.WriteLine(
            $"m5-charge: braced(launched={braced.Launched}, trampled={braced.Trampled}, riderDmg={braced.RiderDmg}) "
                + $"vs open(launched={open.Launched}, trampled={open.Trampled}, riderDmg={open.RiderDmg})"
        );
        Assert.That(braced.Launched, Is.GreaterThan(0), "braced line still suffers launches");
        Assert.That(
            open.Launched,
            Is.GreaterThan(braced.Launched),
            "braced line takes fewer launches than open order"
        );
        Assert.That(
            braced.RiderDmg,
            Is.GreaterThan(open.RiderDmg),
            "bracing damages charging riders"
        );
    }

    [Test]
    public void Decision_2026_10_11_TheFirstSetIncludesSpecialists_DroversWalkAHerdOffTheRoad_WithoutThemTheColumnQueues()
    {
        // S2 17 on data/maps/m5-drovers: a herd grazing squarely on the central road (y = 120 m) ahead of an attacking
        // column. With attacker Drovers, every animal is walked >= 50 m off the road before the vanguard arrives, with
        // no stampede. Without Drovers, the column queues politely behind the herd and arrives later.
        var rules = Rules();
        var map = RepoFiles.LoadRepoMap(Root, "m5-drovers");

        (int VanguardArrivalSec, double MinClearanceM, int Agitated, int PastRoadAt240s) Run(
            bool withDrovers
        )
        {
            var army = new List<string>
            {
                Regiment("a0", "attacker", "fascine-carriers", 100, 8_000, 120_000, 0),
                Regiment("d0", "defender", "infantry", 50, 430_000, 120_000, 18_000),
            };
            if (withDrovers)
            {
                army.Add(Regiment("dr", "attacker", "drovers", 20, 58_000, 104_000, 0));
            }
            string plan =
                "{\"version\":0,\"map\":\"m5-drovers\",\"army\":["
                + string.Join(",", army)
                + "],\"terrain\":[{\"id\":\"h\",\"piece\":\"herd\",\"xMm\":250000,\"yMm\":124000,\"radiusMm\":15000,\"animals\":60}],\"casts\":[]}";
            var battle = new Battle(rules, map, BattlePlan.Load(plan, map, rules), seed: 1);
            var sim = battle.Start(new ThreadedRunner(4));
            var world = sim.World;
            int herdReg = world.Herds!.Regiment[0];
            int arrival = -1;
            double clearance = -1;
            int pastRoadAt240 = 0;
            for (int sec = 1; sec <= 250; sec++)
            {
                sim.Step(SimConstants.TicksPerSecond);
                double front = 0;
                int past = 0;
                for (int u = 0; u < world.Units.HighWater; u++)
                {
                    if (!world.Units.IsAlive(u) || world.UnitRegiment[u] != 0)
                    {
                        continue;
                    }
                    double ux = X(world.Position[u]);
                    if (ux > front)
                    {
                        front = ux;
                    }
                    if (ux > 270)
                    {
                        past++;
                    }
                }
                if (arrival < 0 && front >= 235)
                {
                    arrival = sec;
                    double minDist = double.MaxValue;
                    for (int u = 0; u < world.Units.HighWater; u++)
                    {
                        if (world.Units.IsAlive(u) && world.UnitRegiment[u] == herdReg)
                        {
                            minDist = System.Math.Min(
                                minDist,
                                System.Math.Abs(Y(world.Position[u]) - 120.0)
                            );
                        }
                    }
                    clearance = minDist;
                }
                if (sec == 240)
                {
                    pastRoadAt240 = past;
                }
            }
            int agitated = world.Causes!.Events.Count(e => e.Kind == CauseKind.HerdAgitated);
            return (arrival, clearance, agitated, pastRoadAt240);
        }

        var cleared = Run(withDrovers: true);
        var blocked = Run(withDrovers: false);
        TestContext.Out.WriteLine(
            $"m5-drovers: withDrovers(arrive={cleared.VanguardArrivalSec}s, clear={cleared.MinClearanceM:F1}m, past@240s={cleared.PastRoadAt240s}) "
                + $"vs without(arrive={blocked.VanguardArrivalSec}s, clear={blocked.MinClearanceM:F1}m, past@240s={blocked.PastRoadAt240s})"
        );
        Assert.That(cleared.Agitated, Is.Zero, "drovers never agitate or stampede the herd");
        Assert.That(blocked.Agitated, Is.Zero, "marching soldiers never stampede the herd");
        Assert.That(
            cleared.MinClearanceM,
            Is.GreaterThanOrEqualTo(50.0),
            "every animal is at least 50 m off the road before the vanguard arrives"
        );
        Assert.That(
            cleared.PastRoadAt240s,
            Is.GreaterThan(blocked.PastRoadAt240s),
            "without drovers the column queues behind the herd"
        );
    }
}
