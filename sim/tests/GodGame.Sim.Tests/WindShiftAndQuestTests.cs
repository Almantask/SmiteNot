using System.Globalization;
using System.Linq;
using GodGame.Sim.Hosting;
using GodGame.Sim.Math;
using GodGame.Sim.Rules;

namespace GodGame.Sim.Tests;

/// <summary>
/// Wind shift v0 (spec S2 12.4, 6.3, D9; brief 2026-10-08), neutral-herd outcome exclusion, campaign plan validation,
/// and 3-star side-quest evaluation.
/// </summary>
[TestFixture, Category("Fast")]
public class WindShiftAndQuestTests
{
    private static MapData WideFlat(
        int widthMm = 600_000,
        int depthMm = 210_000,
        int zoneMm = 220_000
    )
    {
        int cols = widthMm / 1_500;
        int rows = depthMm / 1_500;
        return TestBattles.Map((_, _) => 0, cols, rows, zoneMm / 1_000);
    }

    [Test]
    public void Decision_2026_10_08_WindAffectsArrows_TailwindExtendsDefenderArcheryAndHeadwindShortensAttackerShots()
    {
        var rules = RepoData.Rules();
        var map = WideFlat();
        string baseArmies =
            "{\"id\":\"atk\",\"side\":\"attacker\",\"unitType\":\"ranged\",\"soldiers\":200,\"xMm\":205000,\"yMm\":105000,\"facingCentiDegrees\":0},"
            + "{\"id\":\"def\",\"side\":\"defender\",\"unitType\":\"ranged\",\"soldiers\":200,\"xMm\":385000,\"yMm\":105000,\"facingCentiDegrees\":18000}";

        var calmPlan = BattlePlan.Load(
            "{\"version\":0,\"map\":\""
                + map.Id
                + "\",\"army\":["
                + baseArmies
                + "],\"terrain\":[],\"casts\":[]}",
            map,
            rules
        );
        // Circle at x = 540 m, radius 40 m -> west edge at 500 m, > 100 m east of defender archers at 385 m; blows west (18000 cd).
        var windPlan = BattlePlan.Load(
            "{\"version\":0,\"map\":\""
                + map.Id
                + "\",\"army\":["
                + baseArmies
                + "],\"terrain\":[],\"casts\":["
                + "{\"id\":\"gale\",\"power\":\"wind-shift\",\"tick\":0,\"xMm\":540000,\"yMm\":105000,\"radiusMm\":40000,\"headingCd\":18000}"
                + "]}",
            map,
            rules
        );

        var calmSim = new Battle(rules, map, calmPlan, seed: 1).Start(new SerialRunner());
        var windSim = new Battle(rules, map, windPlan, seed: 1).Start(new SerialRunner());

        calmSim.Step(800); // 40 s duel
        windSim.Step(800);

        Assert.That(windSim.World.Casts!.Status[0], Is.EqualTo(CastStatus.Fired));
        Assert.That(
            windSim.World.Causes!.Events.Any(e =>
                e.Kind == CauseKind.WindShifted && e.Subject == 0
            ),
            Is.True,
            "WindShifted event logged when wind-up completes"
        );

        int calmDefAlive = calmSim.World.RegimentAlive[1];
        int calmAtkAlive = calmSim.World.RegimentAlive[0];
        int windDefAlive = windSim.World.RegimentAlive[1];
        int windAtkAlive = windSim.World.RegimentAlive[0];

        int calmAdvantage = calmDefAlive - calmAtkAlive;
        int windAdvantage = windDefAlive - windAtkAlive;
        Assert.That(
            windAdvantage,
            Is.GreaterThanOrEqualTo(calmAdvantage + 10),
            $"Westward Wind shift gives defenders first volley and range advantage (wind diff {windAdvantage} vs calm {calmAdvantage})"
        );
    }

    [Test]
    public void WindShift_FizzlesWithin100mOfRegimentOutline_AndFiresOutside()
    {
        var rules = RepoData.Rules();
        var map = WideFlat();
        string armies =
            "{\"id\":\"atk\",\"side\":\"attacker\",\"unitType\":\"infantry\",\"soldiers\":50,\"xMm\":40000,\"yMm\":105000,\"facingCentiDegrees\":0},"
            + "{\"id\":\"def\",\"side\":\"defender\",\"unitType\":\"ranged\",\"soldiers\":50,\"xMm\":390000,\"yMm\":105000,\"facingCentiDegrees\":18000}";

        // Too close: centre at 500 m, radius 40 m -> west edge at 460 m, only 70 m (< 100 m) from defenders at 390 m.
        var fizzlePlan = BattlePlan.Load(
            "{\"version\":0,\"map\":\""
                + map.Id
                + "\",\"army\":["
                + armies
                + "],\"terrain\":[],\"casts\":["
                + "{\"id\":\"close\",\"power\":\"wind-shift\",\"tick\":0,\"xMm\":500000,\"yMm\":105000,\"radiusMm\":40000,\"headingCd\":18000}"
                + "]}",
            map,
            rules
        );
        var fizzleSim = new Battle(rules, map, fizzlePlan, seed: 1).Start(new SerialRunner());
        fizzleSim.Step(120);
        Assert.That(fizzleSim.World.Casts!.Status[0], Is.EqualTo(CastStatus.Fizzled));
        Assert.That(fizzleSim.World.Casts.Reasons[0], Is.EqualTo(FizzleReasons.TooCloseToDefender));
        WindPlumes.WindAt(
            map,
            fizzlePlan,
            fizzleSim.World.Casts,
            120,
            390_000,
            105_000,
            out long fWx,
            out _
        );
        Assert.That(fWx, Is.EqualTo(0));

        // Legal: centre at 545 m, radius 40 m -> west edge at 505 m, > 100 m from defenders at 390 m.
        var validPlan = BattlePlan.Load(
            "{\"version\":0,\"map\":\""
                + map.Id
                + "\",\"army\":["
                + armies
                + "],\"terrain\":[],\"casts\":["
                + "{\"id\":\"legal\",\"power\":\"wind-shift\",\"tick\":0,\"xMm\":545000,\"yMm\":105000,\"radiusMm\":40000,\"headingCd\":18000}"
                + "]}",
            map,
            rules
        );
        var validSim = new Battle(rules, map, validPlan, seed: 1).Start(new SerialRunner());
        validSim.Step(50); // still in 100-tick wind-up
        WindPlumes.WindAt(
            map,
            validPlan,
            validSim.World.Casts,
            50,
            390_000,
            105_000,
            out long preWx,
            out _
        );
        Assert.That(preWx, Is.EqualTo(0), "No plume during wind-up");

        validSim.Step(60); // tick 110: active!
        WindPlumes.WindAt(
            map,
            validPlan,
            validSim.World.Casts,
            110,
            390_000,
            105_000,
            out long activeWx,
            out _
        );
        Assert.That(
            activeWx,
            Is.LessThan(-4_000),
            "Downwind plume blows west over defenders 115 m past circle edge"
        );

        validSim.Step(1_250); // tick 1360: past 100 + 1200 = 1300 duration
        WindPlumes.WindAt(
            map,
            validPlan,
            validSim.World.Casts,
            1360,
            390_000,
            105_000,
            out long postWx,
            out _
        );
        Assert.That(postWx, Is.EqualTo(0), "Plume ends cleanly after durationTicks");
    }

    [Test]
    public void WindShift_OpposingPlumesCancelInSharedWind()
    {
        var rules = RepoData.Rules();
        var map = TestBattles.Map((_, _) => 0, 400, 300, 40);
        string farArmy =
            "{\"id\":\"def\",\"side\":\"defender\",\"unitType\":\"infantry\",\"soldiers\":50,\"xMm\":580000,\"yMm\":420000,\"facingCentiDegrees\":18000}";
        var plan = BattlePlan.Load(
            "{\"version\":0,\"map\":\""
                + map.Id
                + "\",\"army\":["
                + farArmy
                + "],\"terrain\":[],\"casts\":["
                + "{\"id\":\"east_gale\",\"power\":\"wind-shift\",\"tick\":0,\"xMm\":150000,\"yMm\":105000,\"radiusMm\":50000,\"headingCd\":0},"
                + "{\"id\":\"west_gale\",\"power\":\"wind-shift\",\"tick\":0,\"xMm\":450000,\"yMm\":105000,\"radiusMm\":50000,\"headingCd\":18000}"
                + "]}",
            map,
            rules
        );
        var sim = new Battle(rules, map, plan, seed: 1).Start(new SerialRunner());
        sim.Step(120);

        WindPlumes.WindAt(
            map,
            plan,
            sim.World.Casts,
            120,
            300_000,
            105_000,
            out long midWx,
            out long midWy
        );
        Assert.That(midWx, Is.InRange(-5, 5), "Symmetric opposing plumes cancel at midpoint");
        Assert.That(midWy, Is.EqualTo(0));
    }

    [Test]
    public void WindShift_IsDeterministicAcrossThreadsAndRemapsCastSubjectOnPlanEdit()
    {
        var rules = RepoData.Rules();
        var map = WideFlat();
        string armies =
            "{\"id\":\"atk\",\"side\":\"attacker\",\"unitType\":\"ranged\",\"soldiers\":60,\"xMm\":210000,\"yMm\":105000,\"facingCentiDegrees\":0},"
            + "{\"id\":\"def\",\"side\":\"defender\",\"unitType\":\"ranged\",\"soldiers\":60,\"xMm\":385000,\"yMm\":105000,\"facingCentiDegrees\":18000}";
        var planA = BattlePlan.Load(
            "{\"version\":0,\"map\":\""
                + map.Id
                + "\",\"army\":["
                + armies
                + "],\"terrain\":[],\"casts\":["
                + "{\"id\":\"z_wind\",\"power\":\"wind-shift\",\"tick\":0,\"xMm\":545000,\"yMm\":105000,\"radiusMm\":40000,\"headingCd\":18000}"
                + "]}",
            map,
            rules
        );
        var battle = new Battle(rules, map, planA, seed: 3);
        ulong[] serial = battle.PerSecondHashes(20, new SerialRunner());
        ulong[] threaded = battle.PerSecondHashes(20, new ThreadedRunner(4));
        Assert.That(threaded, Is.EqualTo(serial));

        // Timeline rebase: add cast "a_later" at tick 300 (sorts BEFORE "z_wind" -> z_wind moves from index 0 to index 1!).
        var timeline = new Timeline(battle, new SerialRunner(), new KeyframeStore(long.MaxValue));
        timeline.AdvanceTo(200);
        var planB = BattlePlan.Load(
            "{\"version\":0,\"map\":\""
                + map.Id
                + "\",\"army\":["
                + armies
                + "],\"terrain\":[],\"casts\":["
                + "{\"id\":\"a_later\",\"power\":\"rain\",\"tick\":300,\"xMm\":300000,\"yMm\":105000,\"radiusMm\":40000},"
                + "{\"id\":\"z_wind\",\"power\":\"wind-shift\",\"tick\":0,\"xMm\":545000,\"yMm\":105000,\"radiusMm\":40000,\"headingCd\":18000}"
                + "]}",
            map,
            rules
        );
        int resumed = timeline.Edit(planB);
        Assert.That(resumed, Is.EqualTo(200));
        var shifted = timeline.Simulation.World.Causes!.Events.First(e =>
            e.Kind == CauseKind.WindShifted
        );
        Assert.That(
            shifted.Subject,
            Is.EqualTo(1),
            "WindShifted cast index remapped when an alphabetically earlier cast is added"
        );
    }

    [Test]
    public void BattleOutcomeEvaluator_ExcludesNeutralHerdsFromDefenderCountsAndWipeCheck()
    {
        var rules = RepoData.Rules();
        var map = TestBattles.Map((_, _) => 0, 300, 140, 15);
        string planJson =
            "{\"version\":0,\"map\":\""
            + map.Id
            + "\",\"army\":["
            + "{\"id\":\"atk1\",\"side\":\"attacker\",\"unitType\":\"infantry\",\"soldiers\":200,\"xMm\":10000,\"yMm\":70000,\"facingCentiDegrees\":0},"
            + "{\"id\":\"atk2\",\"side\":\"attacker\",\"unitType\":\"cavalry\",\"soldiers\":100,\"xMm\":10000,\"yMm\":100000,\"facingCentiDegrees\":0},"
            + "{\"id\":\"def\",\"side\":\"defender\",\"unitType\":\"ranged\",\"soldiers\":50,\"xMm\":440000,\"yMm\":70000,\"facingCentiDegrees\":18000}"
            + "],\"terrain\":["
            + HerdAndLightningTests.Herd(225_000, 25_000, 15_000, 60)
            + "],\"casts\":[]}";
        var plan = BattlePlan.Load(planJson, map, rules);
        var battle = new Battle(rules, map, plan, seed: 1);
        var timeline = new Timeline(battle, new SerialRunner(), new KeyframeStore(long.MaxValue));
        timeline.AdvanceTo(3_600);

        var outcome = BattleOutcomeEvaluator.Evaluate(
            timeline.Track,
            LevelOutcomeSpec.DefaultSurvival(4_500)
        );
        Assert.That(
            outcome.DefenderStartingSoldiers,
            Is.EqualTo(50),
            "Neutral herd cattle must not inflate defender starting soldiers"
        );
        Assert.That(outcome.DefenderTotalRegiments, Is.EqualTo(1));
        Assert.That(
            outcome.Kind,
            Is.EqualTo(BattleOutcomeKind.AttackerVictory),
            "Immortal neutral herd must not prevent AllDefendersWiped defeat"
        );
        Assert.That(outcome.Reason, Is.EqualTo(BattleOutcomeReason.AllDefendersWiped));
    }

    [Test]
    public void LevelData_ValidatePlayerPlan_EnforcesHandChargesAllowedPiecesPieceLimitsAndImmutableAttackers()
    {
        var rules = RepoData.Rules();
        var map = TestBattles.Map((_, _) => 0, 300, 140, 40);
        string startJson =
            "{\"version\":0,\"map\":\""
            + map.Id
            + "\",\"army\":["
            + "{\"id\":\"atk\",\"side\":\"attacker\",\"unitType\":\"infantry\",\"soldiers\":100,\"xMm\":20000,\"yMm\":70000,\"facingCentiDegrees\":0},"
            + "{\"id\":\"def\",\"side\":\"defender\",\"unitType\":\"infantry\",\"soldiers\":60,\"xMm\":430000,\"yMm\":70000,\"facingCentiDegrees\":18000}"
            + "],\"terrain\":[{\"id\":\"map_boulder\",\"piece\":\"boulder\",\"xMm\":200000,\"yMm\":40000}],\"casts\":[]}";
        var startPlan = BattlePlan.Load(startJson, map, rules);

        string levelJson =
            "{\"version\":0,\"id\":\"test-lvl\",\"chapter\":\"ch0\",\"title\":\"Test\",\"briefing\":\"Hold.\",\"hint\":\"Use rain.\","
            + "\"map\":\""
            + map.Id
            + "\",\"plan\":\"test.json\",\"seed\":1,"
            + "\"allowedPieces\":[\"boulder\"],\"pieceLimits\":[{\"piece\":\"boulder\",\"max\":1}],"
            + "\"hand\":[{\"power\":\"rain\",\"charges\":1}],"
            + "\"outcome\":{\"variant\":\"survival\",\"sunsetTick\":2000},"
            + "\"sideQuests\":[{\"id\":\"q1\",\"description\":\"Save cast\",\"rule\":{\"kind\":\"min-casts-unused\",\"target\":1}}]}";
        var level = LevelData.Load(levelJson, map, rules);

        // Legal: move defender inside zone, add 1 boulder, cast 1 rain before sunset.
        var legal = BattlePlan.Load(
            "{\"version\":0,\"map\":\""
                + map.Id
                + "\",\"army\":["
                + "{\"id\":\"atk\",\"side\":\"attacker\",\"unitType\":\"infantry\",\"soldiers\":100,\"xMm\":20000,\"yMm\":70000,\"facingCentiDegrees\":0},"
                + "{\"id\":\"def\",\"side\":\"defender\",\"unitType\":\"infantry\",\"soldiers\":60,\"xMm\":425000,\"yMm\":90000,\"facingCentiDegrees\":18000,\"order\":\"open\"}"
                + "],\"terrain\":["
                + "{\"id\":\"map_boulder\",\"piece\":\"boulder\",\"xMm\":200000,\"yMm\":40000},"
                + "{\"id\":\"p_boulder\",\"piece\":\"boulder\",\"xMm\":220000,\"yMm\":80000}"
                + "],\"casts\":[{\"id\":\"c1\",\"power\":\"rain\",\"tick\":100,\"xMm\":225000,\"yMm\":105000,\"radiusMm\":40000}]}",
            map,
            rules
        );
        Assert.That(level.ValidatePlayerPlan(startPlan, legal, out string? err), Is.True, err);

        // Illegal: move attacker.
        var movedAtk = BattlePlan.Load(
            startJson.Replace("\"xMm\":20000", "\"xMm\":25000"),
            map,
            rules
        );
        Assert.That(level.ValidatePlayerPlan(startPlan, movedAtk, out err), Is.False);
        Assert.That(err, Does.Contain("Attacker regiment"));

        // Illegal: delete designer terrain piece.
        var deletedDesigner = BattlePlan.Load(
            startJson.Replace(
                "{\"id\":\"map_boulder\",\"piece\":\"boulder\",\"xMm\":200000,\"yMm\":40000}",
                ""
            ),
            map,
            rules
        );
        Assert.That(level.ValidatePlayerPlan(startPlan, deletedDesigner, out err), Is.False);
        Assert.That(err, Does.Contain("map_boulder"));

        // Illegal: exceed pieceLimits (2 added boulders > max 1).
        var tooManyPieces = BattlePlan.Load(
            startJson.Replace(
                "],\"casts\"",
                ",{\"id\":\"b1\",\"piece\":\"boulder\",\"xMm\":220000,\"yMm\":80000},{\"id\":\"b2\",\"piece\":\"boulder\",\"xMm\":240000,\"yMm\":80000}],\"casts\""
            ),
            map,
            rules
        );
        Assert.That(level.ValidatePlayerPlan(startPlan, tooManyPieces, out err), Is.False);
        Assert.That(err, Does.Contain("Only 1"));

        // Illegal: exceed hand charges (2 rain > 1 charge).
        var tooManyCasts = BattlePlan.Load(
            startJson.Replace(
                "\"casts\":[]",
                "\"casts\":[{\"id\":\"c1\",\"power\":\"rain\",\"tick\":100,\"xMm\":225000,\"yMm\":105000,\"radiusMm\":40000},{\"id\":\"c2\",\"power\":\"rain\",\"tick\":200,\"xMm\":225000,\"yMm\":105000,\"radiusMm\":40000}]"
            ),
            map,
            rules
        );
        Assert.That(level.ValidatePlayerPlan(startPlan, tooManyCasts, out err), Is.False);
        Assert.That(err, Does.Contain("Only 1 charge"));
    }

    [Test]
    public void SideQuestEvaluator_AwardsUpToThreeStarsOnlyOnDefenderVictory()
    {
        var rules = RepoData.Rules();
        var map = TestBattles.Map((_, _) => 0, 300, 140, 40);
        string startJson =
            "{\"version\":0,\"map\":\""
            + map.Id
            + "\",\"army\":["
            + "{\"id\":\"atk\",\"side\":\"attacker\",\"unitType\":\"infantry\",\"soldiers\":100,\"xMm\":20000,\"yMm\":70000,\"facingCentiDegrees\":0},"
            + "{\"id\":\"def\",\"side\":\"defender\",\"unitType\":\"infantry\",\"soldiers\":60,\"xMm\":430000,\"yMm\":70000,\"facingCentiDegrees\":18000}"
            + "],\"terrain\":[],\"casts\":[]}";
        var plan = BattlePlan.Load(startJson, map, rules);
        var level = LevelData.Load(
            "{\"version\":0,\"id\":\"sq\",\"chapter\":\"ch0\",\"map\":\""
                + map.Id
                + "\",\"plan\":\"sq.json\",\"hand\":[{\"power\":\"rain\",\"charges\":2}],\"outcome\":{\"variant\":\"survival\"},"
                + "\"sideQuests\":["
                + "{\"id\":\"q_drown\",\"description\":\"Drown 10\",\"rule\":{\"kind\":\"min-drowned-or-swept\",\"target\":10}},"
                + "{\"id\":\"q_spare\",\"description\":\"Spare 1 cast\",\"rule\":{\"kind\":\"min-casts-unused\",\"target\":1}}"
                + "]}",
            map,
            rules
        );

        var events = Enumerable
            .Range(0, 12)
            .Select(i => new CauseEvent(
                CauseKind.SoldierDrowned,
                100 + i,
                0,
                i,
                CauseLog.None,
                CauseLog.None
            ))
            .ToArray();

        var defeat = new BattleOutcomeResult(
            BattleOutcomeKind.AttackerVictory,
            BattleOutcomeReason.AllDefendersWiped,
            500,
            500,
            3600,
            100,
            80,
            80,
            200,
            0,
            0,
            1,
            60,
            0,
            0,
            1,
            0,
            1,
            0,
            0
        );
        var lossStars = SideQuestEvaluator.Evaluate(level, plan, plan, defeat, events);
        Assert.That(lossStars.StarsEarned, Is.Zero, "Defeat never awards stars");

        var victory = new BattleOutcomeResult(
            BattleOutcomeKind.DefenderVictory,
            BattleOutcomeReason.AttackerArmyRouted,
            800,
            800,
            3600,
            100,
            10,
            10,
            900,
            1,
            0,
            1,
            60,
            55,
            0,
            0,
            1,
            1,
            0,
            0
        );
        var winStars = SideQuestEvaluator.Evaluate(level, plan, plan, victory, events);
        Assert.That(winStars.StarsEarned, Is.EqualTo(3));
        Assert.That(winStars.Quests.All(q => q.Completed), Is.True);
    }
}
