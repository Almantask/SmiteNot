using GodGame.Sim.Hosting;
using GodGame.Sim.Rules;

namespace GodGame.Sim.Scenarios;

/// <summary>
/// Verifies every playable Chapter 0 campaign level in <c>data/levels/chapter-0/</c>:
/// 1) Untouched starting plan loses (<see cref="BattleOutcomeKind.AttackerVictory"/>), proving no level is self-winning.
/// 2) A legal player plan (validated via <see cref="LevelData.ValidatePlayerPlan"/>) wins (<see cref="BattleOutcomeKind.DefenderVictory"/>)
///    and earns stars via <see cref="SideQuestEvaluator"/>.
/// </summary>
[TestFixture, Category("Slow")]
public class CampaignLevelsScenarios
{
    private static (Ruleset Rules, MapData Map, LevelData Level, BattlePlan StartPlan) LoadLevel(
        string levelFile
    )
    {
        string root = RepoFiles.FindRoot(TestContext.CurrentContext.TestDirectory);
        var rules = RepoFiles.LoadRepoRules(root);
        string levelPath = Path.Combine(root, "data", "levels", "chapter-0", levelFile);
        var header = LevelData.Load(File.ReadAllText(levelPath), null, rules, levelFile);
        var map = RepoFiles.LoadRepoMap(root, header.MapId);
        var level = LevelData.Load(File.ReadAllText(levelPath), map, rules, levelFile);
        string planPath = Path.Combine(root, "data", "plans", level.PlanFile);
        var startPlan = BattlePlan.Load(File.ReadAllText(planPath), map, rules);
        Assert.That(level.ValidatePlayerPlan(startPlan, startPlan, out string? err), Is.True, err);
        return (rules, map, level, startPlan);
    }

    private static (BattleOutcomeResult Outcome, LevelStarSummary Stars) PlayLevel(
        Ruleset rules,
        MapData map,
        LevelData level,
        BattlePlan startPlan,
        BattlePlan candidatePlan
    )
    {
        Assert.That(
            level.ValidatePlayerPlan(startPlan, candidatePlan, out string? err),
            Is.True,
            $"Candidate plan rejected: {err}"
        );
        var battle = new Battle(rules, map, candidatePlan, (ulong)level.Seed);
        var timeline = new Timeline(
            battle,
            new ThreadedRunner(4),
            new KeyframeStore(long.MaxValue)
        );
        timeline.AdvanceTo(level.Outcome.SunsetTick + 40);
        var outcome = BattleOutcomeEvaluator.Evaluate(timeline.Track, level.Outcome);
        var events = timeline.Simulation.World.Causes!.Events;
        var stars = SideQuestEvaluator.Evaluate(level, startPlan, candidatePlan, outcome, events);
        TestContext.Out.WriteLine(
            $"[{level.Id}] {outcome.Kind} ({outcome.Reason}) at {outcome.DecidedTick / 20}s | atk {outcome.AttackerAliveSoldiers}/{outcome.AttackerStartingSoldiers} (lost/rout {outcome.AttackerLostOrRoutedPermille}‰) | def {outcome.DefenderAliveSoldiers}/{outcome.DefenderStartingSoldiers} | objPeak {outcome.ObjectivePeakHoldTicks} | stars {stars.StarsEarned}/{stars.MaxStars}: "
                + string.Join(
                    ", ",
                    stars.Quests.Select(q =>
                        $"{q.Id}={q.Completed}({q.CurrentValue}/{q.TargetValue})"
                    )
                )
        );
        return (outcome, stars);
    }

    [Test]
    public void Level01_FloodedFord_LosesUntouched_AndWinsWithUpstreamRain()
    {
        var (rules, map, level, startPlan) = LoadLevel("01-flooded-ford.json");
        var (untouched, untouchedStars) = PlayLevel(rules, map, level, startPlan, startPlan);
        Assert.That(untouched.Kind, Is.EqualTo(BattleOutcomeKind.AttackerVictory));
        Assert.That(untouchedStars.StarsEarned, Is.Zero);

        string winJson = File.ReadAllText(
                Path.Combine(
                    RepoFiles.FindRoot(TestContext.CurrentContext.TestDirectory),
                    "data",
                    "plans",
                    level.PlanFile
                )
            )
            .Replace(
                "\"casts\": []",
                "\"casts\": [{\"id\":\"upstream_storm\",\"power\":\"rain\",\"tick\":200,\"xMm\":240000,\"yMm\":440000,\"radiusMm\":80000}]"
            );
        var winPlan = BattlePlan.Load(winJson, map, rules);
        var (won, stars) = PlayLevel(rules, map, level, startPlan, winPlan);
        Assert.That(won.Kind, Is.EqualTo(BattleOutcomeKind.DefenderVictory));
        Assert.That(stars.StarsEarned, Is.GreaterThanOrEqualTo(2));
    }

    [Test]
    public void Level02_RottedSpan_LosesUntouched_AndWinsWithRotAndUpstreamRain()
    {
        var (rules, map, level, startPlan) = LoadLevel("02-rotted-span.json");
        var (untouched, _) = PlayLevel(rules, map, level, startPlan, startPlan);
        Assert.That(untouched.Kind, Is.EqualTo(BattleOutcomeKind.AttackerVictory));

        string winJson = File.ReadAllText(
                Path.Combine(
                    RepoFiles.FindRoot(TestContext.CurrentContext.TestDirectory),
                    "data",
                    "plans",
                    level.PlanFile
                )
            )
            .Replace(
                "\"casts\": []",
                "\"casts\": ["
                    + "{\"id\":\"rot_1\",\"power\":\"rot\",\"tick\":0,\"xMm\":180000,\"yMm\":45000,\"radiusMm\":20000},"
                    + "{\"id\":\"rot_2\",\"power\":\"rot\",\"tick\":20,\"xMm\":180000,\"yMm\":45000,\"radiusMm\":20000},"
                    + "{\"id\":\"north_rain\",\"power\":\"rain\",\"tick\":60,\"xMm\":180000,\"yMm\":195000,\"radiusMm\":40000}"
                    + "]"
            )
            .Replace(
                "\"terrain\": [",
                "\"terrain\": ["
                    + "{\"id\":\"ford_hedge_1\",\"piece\":\"hedgerow\",\"points\":[[212000,95000],[212000,150000]]},"
            );
        var winPlan = BattlePlan.Load(winJson, map, rules);
        var (won, stars) = PlayLevel(rules, map, level, startPlan, winPlan);
        Assert.That(won.Kind, Is.EqualTo(BattleOutcomeKind.DefenderVictory));
        Assert.That(stars.StarsEarned, Is.GreaterThanOrEqualTo(2));
    }

    [Test]
    public void Level03_ThunderOnTheRidge_LosesUntouched_AndWinsWithStampedesAndWindShift()
    {
        var (rules, map, level, startPlan) = LoadLevel("03-thunder-on-the-ridge.json");
        var (untouched, _) = PlayLevel(rules, map, level, startPlan, startPlan);
        Assert.That(untouched.Kind, Is.EqualTo(BattleOutcomeKind.AttackerVictory));

        string winJson = File.ReadAllText(
                Path.Combine(
                    RepoFiles.FindRoot(TestContext.CurrentContext.TestDirectory),
                    "data",
                    "plans",
                    level.PlanFile
                )
            )
            .Replace("\"xMm\": 450000", "\"xMm\": 392000")
            .Replace("\"xMm\": 468000", "\"xMm\": 412000")
            .Replace(
                "\"casts\": []",
                "\"casts\": ["
                    + "{\"id\":\"strike_grove\",\"power\":\"lightning\",\"tick\":1900,\"xMm\":235000,\"yMm\":220000,\"radiusMm\":30000,\"headingCd\":27000},"
                    + "{\"id\":\"archer_wind\",\"power\":\"wind-shift\",\"tick\":2500,\"xMm\":430000,\"yMm\":230000,\"radiusMm\":40000,\"headingCd\":22500}"
                    + "]"
            )
            .Replace(
                "\"terrain\": [",
                "\"terrain\": ["
                    + "{\"id\":\"road_hedge_1\",\"piece\":\"hedgerow\",\"points\":[[285000,45000],[285000,99000]]},"
                    + "{\"id\":\"road_hedge_2\",\"piece\":\"hedgerow\",\"points\":[[272000,45000],[272000,99000]]},"
            );
        var winPlan = BattlePlan.Load(winJson, map, rules);
        var (won, stars) = PlayLevel(rules, map, level, startPlan, winPlan);
        Assert.That(won.Kind, Is.EqualTo(BattleOutcomeKind.DefenderVictory));
        Assert.That(stars.StarsEarned, Is.GreaterThanOrEqualTo(2));
    }

    [Test]
    public void Level04_DesignGateB_LosesUntouched_AndWinsWithCombinedToolkit()
    {
        var (rules, map, level, startPlan) = LoadLevel("b1-river-crossing.json");
        var (untouched, _) = PlayLevel(rules, map, level, startPlan, startPlan);
        Assert.That(untouched.Kind, Is.EqualTo(BattleOutcomeKind.AttackerVictory));

        string winJson = File.ReadAllText(
                Path.Combine(
                    RepoFiles.FindRoot(TestContext.CurrentContext.TestDirectory),
                    "data",
                    "plans",
                    level.PlanFile
                )
            )
            .Replace(
                "\"casts\": []",
                "\"casts\": ["
                    + "{\"id\":\"rot_bridge_1\",\"power\":\"rot\",\"tick\":0,\"xMm\":390000,\"yMm\":225000,\"radiusMm\":25000},"
                    + "{\"id\":\"rot_bridge_2\",\"power\":\"rot\",\"tick\":20,\"xMm\":390000,\"yMm\":225000,\"radiusMm\":25000},"
                    + "{\"id\":\"flood_north_1\",\"power\":\"rain\",\"tick\":0,\"xMm\":390000,\"yMm\":455000,\"radiusMm\":80000},"
                    + "{\"id\":\"flood_north_2\",\"power\":\"rain\",\"tick\":1200,\"xMm\":390000,\"yMm\":455000,\"radiusMm\":80000},"
                    + "{\"id\":\"bluff_tailwind\",\"power\":\"wind-shift\",\"tick\":1800,\"xMm\":725000,\"yMm\":270000,\"radiusMm\":50000,\"headingCd\":18000}"
                    + "]"
            )
            .Replace(
                "\"terrain\": [",
                "\"terrain\": ["
                    + "{\"id\":\"bluff_wall_n\",\"piece\":\"drystone-wall\",\"points\":[[418000,368000],[418000,418000]]},"
                    + "{\"id\":\"bluff_hedge_s\",\"piece\":\"hedgerow\",\"points\":[[418000,115000],[418000,165000]]},"
            );
        var winPlan = BattlePlan.Load(winJson, map, rules);
        var (won, stars) = PlayLevel(rules, map, level, startPlan, winPlan);
        Assert.That(won.Kind, Is.EqualTo(BattleOutcomeKind.DefenderVictory));
        Assert.That(stars.StarsEarned, Is.GreaterThanOrEqualTo(2));
    }
}
