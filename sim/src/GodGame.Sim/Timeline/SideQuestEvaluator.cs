using System;
using System.Collections.Generic;

namespace GodGame.Sim
{
    /// <summary>Evaluated status of one side quest on a campaign level.</summary>
    public sealed class SideQuestStatus
    {
        public SideQuestStatus(
            string id,
            string description,
            bool completed,
            int currentValue,
            int targetValue
        )
        {
            Id = id;
            Description = description;
            Completed = completed;
            CurrentValue = currentValue;
            TargetValue = targetValue;
        }

        public string Id { get; }
        public string Description { get; }
        public bool Completed { get; }
        public int CurrentValue { get; }
        public int TargetValue { get; }
    }

    /// <summary>
    /// Deterministic 3-star campaign summary: 1 star for winning the level (<see cref="BattleOutcomeKind.DefenderVictory"/>),
    /// plus 1 star per completed side quest (up to 3 stars total). Losing or ongoing battles earn 0 stars, though individual
    /// side-quest progress is still reported for live HUD feedback.
    /// </summary>
    public sealed class LevelStarSummary
    {
        public LevelStarSummary(
            int starsEarned,
            int maxStars,
            bool victoryAchieved,
            IReadOnlyList<SideQuestStatus> quests
        )
        {
            StarsEarned = starsEarned;
            MaxStars = maxStars;
            VictoryAchieved = victoryAchieved;
            Quests = quests;
        }

        public int StarsEarned { get; }
        public int MaxStars { get; }
        public bool VictoryAchieved { get; }
        public IReadOnlyList<SideQuestStatus> Quests { get; }
    }

    /// <summary>Evaluates campaign side quests and 3-star ratings from simulation state (Golden Rule 1).</summary>
    public static class SideQuestEvaluator
    {
        public static LevelStarSummary Evaluate(
            LevelData level,
            BattlePlan startingPlan,
            BattlePlan candidatePlan,
            BattleOutcomeResult outcome,
            IReadOnlyList<CauseEvent> events
        )
        {
            if (level == null)
            {
                throw new ArgumentNullException(nameof(level));
            }
            if (startingPlan == null)
            {
                throw new ArgumentNullException(nameof(startingPlan));
            }
            if (candidatePlan == null)
            {
                throw new ArgumentNullException(nameof(candidatePlan));
            }
            if (outcome == null)
            {
                throw new ArgumentNullException(nameof(outcome));
            }
            if (events == null)
            {
                throw new ArgumentNullException(nameof(events));
            }

            bool won = outcome.Kind == BattleOutcomeKind.DefenderVictory;
            int maxTick = outcome.DecidedTick > 0 ? outcome.DecidedTick : outcome.EvaluatedTick;

            int drowned = 0;
            int segmentsFailed = 0;
            int stampedes = 0;
            int ridersThrown = 0;
            for (int i = 0; i < events.Count; i++)
            {
                var ev = events[i];
                if (ev.Tick > maxTick)
                {
                    continue;
                }
                switch (ev.Kind)
                {
                    case CauseKind.SoldierDrowned:
                        drowned++;
                        break;
                    case CauseKind.SegmentFailed:
                        segmentsFailed++;
                        break;
                    case CauseKind.HerdStampeded:
                        stampedes++;
                        break;
                    case CauseKind.RiderThrown:
                        ridersThrown++;
                        break;
                }
            }

            int addedCasts = System.Math.Max(
                0,
                candidatePlan.Casts.Count - startingPlan.Casts.Count
            );
            int unusedCasts = System.Math.Max(0, level.TotalHandCharges - addedCasts);
            int defenderLost = System.Math.Max(
                0,
                outcome.DefenderStartingSoldiers - outcome.DefenderAliveSoldiers
            );
            int defenderLostPermille =
                outcome.DefenderStartingSoldiers <= 0
                    ? 0
                    : defenderLost * 1000 / outcome.DefenderStartingSoldiers;

            var statuses = new SideQuestStatus[level.SideQuests.Count];
            int questStars = 0;
            for (int i = 0; i < level.SideQuests.Count; i++)
            {
                var q = level.SideQuests[i];
                bool met = false;
                int current = 0;
                int target = q.Rule?.Target ?? 0;
                if (q.Rule != null)
                {
                    switch (q.Rule.Kind)
                    {
                        case SideQuestRuleKind.MaxDefenderLostPermille:
                            current = defenderLostPermille;
                            met = won && defenderLostPermille <= target;
                            break;
                        case SideQuestRuleKind.MinCastsUnused:
                            current = unusedCasts;
                            met = won && unusedCasts >= target;
                            break;
                        case SideQuestRuleKind.MinDrownedOrSwept:
                            current = drowned;
                            met = drowned >= target;
                            break;
                        case SideQuestRuleKind.MinSegmentsFailed:
                            current = segmentsFailed;
                            met = segmentsFailed >= target;
                            break;
                        case SideQuestRuleKind.MinStampedes:
                            current = stampedes;
                            met = stampedes >= target;
                            break;
                        case SideQuestRuleKind.MaxObjectiveHoldTicks:
                            current = outcome.ObjectivePeakHoldTicks;
                            met = won && outcome.ObjectivePeakHoldTicks <= target;
                            break;
                        case SideQuestRuleKind.DecidedBeforeTick:
                            current = outcome.DecidedTick;
                            met = won && outcome.DecidedTick > 0 && outcome.DecidedTick <= target;
                            break;
                        case SideQuestRuleKind.MinRidersThrown:
                            current = ridersThrown;
                            met = ridersThrown >= target;
                            break;
                    }
                }
                statuses[i] = new SideQuestStatus(q.Id, q.Description, met && won, current, target);
                if (met && won && questStars < 2)
                {
                    questStars++;
                }
            }

            int maxStars = System.Math.Min(3, 1 + level.SideQuests.Count);
            int earned = won ? 1 + questStars : 0;
            return new LevelStarSummary(earned, maxStars, won, statuses);
        }
    }
}
