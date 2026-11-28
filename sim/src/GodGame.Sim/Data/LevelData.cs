using System;
using System.Collections.Generic;
using GodGame.Sim.Rules;
using GodGame.Sim.Rules.Json;

namespace GodGame.Sim
{
    /// <summary>Campaign battle win condition variant (spec S2 section 7.5; outcomes.json draft).</summary>
    public enum LevelOutcomeVariant
    {
        Survival = 0,
        Objective = 1,
    }

    /// <summary>Integer specification of how a battle or campaign level is won or lost.</summary>
    public sealed class LevelOutcomeSpec
    {
        public const int DefaultSunsetTick = 3_600;
        public const int MaxSunsetTick = 18_000;
        public const int DefaultObjectiveMinSoldiers = 50;
        public const int DefaultObjectiveHoldTicks = 600;
        public const int MaxObjectivePoints = 8;
        public const int DefaultArmyRoutPermille = 700;

        public LevelOutcomeSpec(
            LevelOutcomeVariant variant,
            int sunsetTick,
            int armyRoutPermille,
            int[]? objectivePolygonMm = null,
            int objectiveMinSoldiers = DefaultObjectiveMinSoldiers,
            int objectiveHoldTicks = DefaultObjectiveHoldTicks
        )
        {
            Variant = variant;
            SunsetTick = sunsetTick;
            ArmyRoutPermille = armyRoutPermille;
            ObjectivePolygonMm = objectivePolygonMm ?? Array.Empty<int>();
            ObjectiveMinSoldiers = objectiveMinSoldiers;
            ObjectiveHoldTicks = objectiveHoldTicks;
        }

        public LevelOutcomeVariant Variant { get; }

        public int SunsetTick { get; }

        public int ArmyRoutPermille { get; }

        /// <summary>Alternating [x0, y0, x1, y1, ...] in mm; empty unless <see cref="Variant"/> is <see cref="LevelOutcomeVariant.Objective"/>.</summary>
        public int[] ObjectivePolygonMm { get; }

        public int ObjectivePointCount => ObjectivePolygonMm.Length / 2;

        public int ObjectiveMinSoldiers { get; }

        public int ObjectiveHoldTicks { get; }

        public static LevelOutcomeSpec DefaultSurvival(int sunsetTick = DefaultSunsetTick) =>
            new LevelOutcomeSpec(LevelOutcomeVariant.Survival, sunsetTick, DefaultArmyRoutPermille);
    }

    /// <summary>One power slot in a level's hand and how many charges the player brings.</summary>
    public sealed class LevelPowerEntry
    {
        public LevelPowerEntry(string powerId, int charges, bool pending = false, string note = "")
        {
            PowerId = powerId;
            Charges = charges;
            Pending = pending;
            Note = note;
        }

        public string PowerId { get; }
        public int Charges { get; }
        public bool Pending { get; }
        public string Note { get; }
    }

    /// <summary>Optional cap on how many additional terrain pieces of a kind the player may place on a level.</summary>
    public sealed class LevelPieceLimit
    {
        public LevelPieceLimit(string pieceId, int maxCount)
        {
            PieceId = pieceId;
            MaxCount = maxCount;
        }

        public string PieceId { get; }
        public int MaxCount { get; }
    }

    /// <summary>Deterministic integer rule used to evaluate a campaign side quest.</summary>
    public enum SideQuestRuleKind
    {
        None = 0,
        MaxDefenderLostPermille = 1,
        MinCastsUnused = 2,
        MinDrownedOrSwept = 3,
        MinSegmentsFailed = 4,
        MinStampedes = 5,
        MaxObjectiveHoldTicks = 6,
        DecidedBeforeTick = 7,
        MinRidersThrown = 8,
    }

    /// <summary>Rule parameters for one optional side quest.</summary>
    public sealed class SideQuestRule
    {
        public SideQuestRule(SideQuestRuleKind kind, int target)
        {
            Kind = kind;
            Target = target;
        }

        public SideQuestRuleKind Kind { get; }
        public int Target { get; }
    }

    /// <summary>One optional side quest on a campaign level.</summary>
    public sealed class LevelSideQuest
    {
        public LevelSideQuest(string id, string description, SideQuestRule? rule = null)
        {
            Id = id;
            Description = description;
            Rule = rule;
        }

        public string Id { get; }
        public string Description { get; }
        public SideQuestRule? Rule { get; }
    }

    /// <summary>
    /// Level definition v0 (<c>data/levels/&lt;chapter&gt;/&lt;id&gt;.json</c>; plan section 3.8): links a map, a starting
    /// plan, the allowed terrain pieces (and optional per-piece caps), the hand of god powers, outcome criteria
    /// (<see cref="LevelOutcomeSpec"/>), side quests and teaching flags.
    /// </summary>
    public sealed class LevelData
    {
        public const int FormatVersion = 0;

        private LevelData(
            string id,
            string chapter,
            string title,
            string briefing,
            string hint,
            string mapId,
            string planFile,
            int seed,
            string[] allowedPieces,
            LevelPieceLimit[] pieceLimits,
            LevelPowerEntry[] hand,
            LevelPowerEntry[] pendingPowers,
            LevelOutcomeSpec outcome,
            LevelSideQuest[] sideQuests,
            string[] teachingFlags
        )
        {
            Id = id;
            Chapter = chapter;
            Title = title;
            Briefing = briefing;
            Hint = hint;
            MapId = mapId;
            PlanFile = planFile;
            Seed = seed;
            AllowedPieces = allowedPieces;
            PieceLimits = pieceLimits;
            Hand = hand;
            PendingPowers = pendingPowers;
            Outcome = outcome;
            SideQuests = sideQuests;
            TeachingFlags = teachingFlags;
        }

        public string Id { get; }
        public string Chapter { get; }
        public string Title { get; }
        public string Briefing { get; }
        public string Hint { get; }
        public string MapId { get; }
        public string PlanFile { get; }
        public int Seed { get; }
        public IReadOnlyList<string> AllowedPieces { get; }
        public IReadOnlyList<LevelPieceLimit> PieceLimits { get; }
        public IReadOnlyList<LevelPowerEntry> Hand { get; }
        public IReadOnlyList<LevelPowerEntry> PendingPowers { get; }
        public LevelOutcomeSpec Outcome { get; }
        public IReadOnlyList<LevelSideQuest> SideQuests { get; }
        public IReadOnlyList<string> TeachingFlags { get; }

        /// <summary>Total active power charges granted across the level's hand.</summary>
        public int TotalHandCharges
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < Hand.Count; i++)
                {
                    sum += Hand[i].Charges;
                }
                return sum;
            }
        }

        /// <summary>Maximum number of charges granted for <paramref name="powerId"/>, or 0 if not in hand.</summary>
        public int ChargesForPower(string powerId)
        {
            int sum = 0;
            for (int i = 0; i < Hand.Count; i++)
            {
                if (string.Equals(Hand[i].PowerId, powerId, StringComparison.Ordinal))
                {
                    sum += Hand[i].Charges;
                }
            }
            return sum;
        }

        /// <summary>Whether the player may place <paramref name="pieceId"/>, and its optional cap (-1 when uncapped).</summary>
        public bool AllowsPiece(string pieceId, out int maxCount)
        {
            maxCount = 0;
            bool allowed = false;
            for (int i = 0; i < AllowedPieces.Count; i++)
            {
                if (string.Equals(AllowedPieces[i], pieceId, StringComparison.Ordinal))
                {
                    allowed = true;
                    break;
                }
            }
            if (!allowed)
            {
                return false;
            }
            maxCount = -1;
            for (int i = 0; i < PieceLimits.Count; i++)
            {
                if (string.Equals(PieceLimits[i].PieceId, pieceId, StringComparison.Ordinal))
                {
                    maxCount = PieceLimits[i].MaxCount;
                    break;
                }
            }
            return maxCount != 0;
        }

        /// <summary>
        /// Validates that <paramref name="candidatePlan"/> is a legal campaign edit of <paramref name="startingPlan"/>:
        /// attacker army unchanged, defender roster unchanged (deployment moves, facing, order and Spademen ditches allowed),
        /// designer terrain pieces preserved, player terrain pieces within <see cref="AllowedPieces"/> and <see cref="PieceLimits"/>,
        /// and casts within <see cref="Hand"/> charges and before <see cref="LevelOutcomeSpec.SunsetTick"/>.
        /// </summary>
        public bool ValidatePlayerPlan(
            BattlePlan startingPlan,
            BattlePlan candidatePlan,
            out string? error
        )
        {
            if (startingPlan == null)
            {
                throw new ArgumentNullException(nameof(startingPlan));
            }
            if (candidatePlan == null)
            {
                throw new ArgumentNullException(nameof(candidatePlan));
            }
            if (!string.Equals(candidatePlan.MapId, MapId, StringComparison.Ordinal))
            {
                error =
                    "Plan map \""
                    + candidatePlan.MapId
                    + "\" does not match level map \""
                    + MapId
                    + "\".";
                return false;
            }

            // 1. Army: every starting regiment must remain with matching id, side, unitType and soldiers; attackers may not move or change order.
            if (candidatePlan.Army.Count != startingPlan.Army.Count)
            {
                error =
                    "Campaign levels keep a fixed army roster; regiments cannot be added or removed.";
                return false;
            }
            for (int i = 0; i < startingPlan.Army.Count; i++)
            {
                var startReg = startingPlan.Army[i];
                var candReg = candidatePlan.Army[i];
                if (
                    !string.Equals(startReg.Id, candReg.Id, StringComparison.Ordinal)
                    || startReg.Side != candReg.Side
                    || !string.Equals(startReg.UnitType, candReg.UnitType, StringComparison.Ordinal)
                    || startReg.Soldiers != candReg.Soldiers
                )
                {
                    error =
                        "Regiment \"" + startReg.Id + "\" cannot change side, unit type or size.";
                    return false;
                }
                if (startReg.Side == Side.Attacker && !SameRegimentPlacement(startReg, candReg))
                {
                    error =
                        "Attacker regiment \""
                        + startReg.Id
                        + "\" cannot be moved or reordered by the defender.";
                    return false;
                }
            }

            // 2. Terrain: designer starting pieces must remain intact; added pieces must be allowed and within pieceLimits.
            for (int i = 0; i < startingPlan.Terrain.Count; i++)
            {
                var designer = startingPlan.Terrain[i];
                var found = FindPiece(candidatePlan.Terrain, designer.Id);
                if (found == null || !SamePiece(designer, found))
                {
                    error =
                        "Map terrain piece \""
                        + designer.Id
                        + "\" is part of the level and cannot be removed or edited.";
                    return false;
                }
            }
            for (int i = 0; i < candidatePlan.Terrain.Count; i++)
            {
                var piece = candidatePlan.Terrain[i];
                if (FindPiece(startingPlan.Terrain, piece.Id) != null)
                {
                    continue;
                }
                string kind = piece.Rules.Id;
                if (!AllowsPiece(kind, out int maxCount))
                {
                    error = "Terrain piece \"" + kind + "\" is not available on this level.";
                    return false;
                }
                if (
                    maxCount >= 0
                    && CountAddedPiecesOfKind(startingPlan.Terrain, candidatePlan.Terrain, kind)
                        > maxCount
                )
                {
                    error =
                        "Only " + maxCount + " \"" + kind + "\" piece(s) allowed on this level.";
                    return false;
                }
            }

            // 3. Casts: designer casts (if any) preserved; player casts must come from Hand within charge budget.
            for (int i = 0; i < startingPlan.Casts.Count; i++)
            {
                var startCast = startingPlan.Casts[i];
                var found = FindCast(candidatePlan.Casts, startCast.Id);
                if (found == null || !SameCast(startCast, found))
                {
                    error = "Starting cast \"" + startCast.Id + "\" cannot be removed or modified.";
                    return false;
                }
            }
            for (int i = 0; i < candidatePlan.Casts.Count; i++)
            {
                var cast = candidatePlan.Casts[i];
                if (FindCast(startingPlan.Casts, cast.Id) != null)
                {
                    continue;
                }
                string powerId = cast.Power.Id;
                int allowedCharges = ChargesForPower(powerId);
                if (allowedCharges <= 0)
                {
                    error = "Power \"" + powerId + "\" is not in your hand on this level.";
                    return false;
                }
                int used = CountAddedCastsOfPower(startingPlan.Casts, candidatePlan.Casts, powerId);
                if (used > allowedCharges)
                {
                    error =
                        "Only "
                        + allowedCharges
                        + " charge(s) of \""
                        + powerId
                        + "\" available on this level.";
                    return false;
                }
                if (cast.Tick > Outcome.SunsetTick)
                {
                    error =
                        "Cast \""
                        + cast.Id
                        + "\" is queued after sunset ("
                        + (Outcome.SunsetTick / SimConstants.TicksPerSecond)
                        + "s).";
                    return false;
                }
            }

            error = null;
            return true;
        }

        private static int CountAddedPiecesOfKind(
            IReadOnlyList<PlannedPiece> starting,
            IReadOnlyList<PlannedPiece> candidate,
            string kind
        )
        {
            int count = 0;
            for (int i = 0; i < candidate.Count; i++)
            {
                var p = candidate[i];
                if (
                    string.Equals(p.Rules.Id, kind, StringComparison.Ordinal)
                    && FindPiece(starting, p.Id) == null
                )
                {
                    count++;
                }
            }
            return count;
        }

        private static int CountAddedCastsOfPower(
            IReadOnlyList<PlannedCast> starting,
            IReadOnlyList<PlannedCast> candidate,
            string powerId
        )
        {
            int count = 0;
            for (int i = 0; i < candidate.Count; i++)
            {
                var c = candidate[i];
                if (
                    string.Equals(c.Power.Id, powerId, StringComparison.Ordinal)
                    && FindCast(starting, c.Id) == null
                )
                {
                    count++;
                }
            }
            return count;
        }

        private static PlannedPiece? FindPiece(IReadOnlyList<PlannedPiece> list, string id)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Id, id, StringComparison.Ordinal))
                {
                    return list[i];
                }
            }
            return null;
        }

        private static PlannedCast? FindCast(IReadOnlyList<PlannedCast> list, string id)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Id, id, StringComparison.Ordinal))
                {
                    return list[i];
                }
            }
            return null;
        }

        private static bool SameRegimentPlacement(PlannedRegiment a, PlannedRegiment b) =>
            a.XMm == b.XMm
            && a.YMm == b.YMm
            && a.FacingCentiDegrees == b.FacingCentiDegrees
            && a.Open == b.Open
            && (a.DitchMm == null) == (b.DitchMm == null)
            && (a.DitchMm == null || SamePoints(a.DitchMm, b.DitchMm!));

        private static bool SamePiece(PlannedPiece a, PlannedPiece b) =>
            string.Equals(a.Id, b.Id, StringComparison.Ordinal)
            && string.Equals(a.Rules.Id, b.Rules.Id, StringComparison.Ordinal)
            && a.WidthMm == b.WidthMm
            && a.DepthMm == b.DepthMm
            && a.HeightMm == b.HeightMm
            && a.LitresPerSecond == b.LitresPerSecond
            && a.RadiusMm == b.RadiusMm
            && a.Animals == b.Animals
            && SamePoints(a.PointsMm, b.PointsMm);

        private static bool SameCast(PlannedCast a, PlannedCast b) =>
            string.Equals(a.Power.Id, b.Power.Id, StringComparison.Ordinal)
            && a.Tick == b.Tick
            && a.XMm == b.XMm
            && a.YMm == b.YMm
            && a.RadiusMm == b.RadiusMm
            && a.HeadingCd == b.HeadingCd;

        private static bool SamePoints(int[] a, int[] b)
        {
            if (a.Length != b.Length)
            {
                return false;
            }
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i])
                {
                    return false;
                }
            }
            return true;
        }

        public static LevelData Load(
            string json,
            MapData? map = null,
            Ruleset? rules = null,
            string fileName = "level.json"
        )
        {
            if (json == null)
            {
                throw new ArgumentNullException(nameof(json));
            }
            var root = JsonReader.Parse(json, fileName);
            root.OnlyKeys(
                "$comment",
                "version",
                "id",
                "chapter",
                "title",
                "briefing",
                "hint",
                "map",
                "plan",
                "seed",
                "allowedPieces",
                "pieceLimits",
                "hand",
                "pendingPowers",
                "outcome",
                "sideQuests",
                "teachingFlags"
            );
            if (root.Int("version", 0, FormatVersion) != FormatVersion)
            {
                throw new DataFormatException("level.json: version must be 0.");
            }
            string id = DataIds.Require(root["id"]);
            string chapter = DataIds.Require(root["chapter"]);
            string title = root.Has("title") ? root.Str("title") : id;
            string briefing = root.Has("briefing") ? root.Str("briefing") : string.Empty;
            string hint = root.Has("hint") ? root.Str("hint") : string.Empty;
            string mapId = DataIds.Require(root["map"]);
            if (map != null && !string.Equals(mapId, map.Id, StringComparison.Ordinal))
            {
                throw new DataFormatException(
                    "level.json: built for map \"" + mapId + "\", not \"" + map.Id + "\"."
                );
            }
            string planFile = root.Str("plan");
            if (string.IsNullOrWhiteSpace(planFile))
            {
                throw new DataFormatException("level.json: plan file cannot be empty.");
            }
            int seed = root.Has("seed") ? root.Int("seed", 0, int.MaxValue) : 1;

            var allowedPieces = ReadPieceIds(root, "allowedPieces", rules);
            var pieceLimits = ReadPieceLimits(root, allowedPieces, rules);
            var hand = ReadPowerList(root, "hand", rules, allowMissingPower: false);
            var pending = root.Has("pendingPowers")
                ? ReadPowerList(root, "pendingPowers", rules, allowMissingPower: true)
                : Array.Empty<LevelPowerEntry>();
            var outcome = ReadOutcome(root["outcome"], map);
            var quests = ReadSideQuests(root);
            var flags = ReadFlags(root);

            return new LevelData(
                id,
                chapter,
                title,
                briefing,
                hint,
                mapId,
                planFile,
                seed,
                allowedPieces,
                pieceLimits,
                hand,
                pending,
                outcome,
                quests,
                flags
            );
        }

        private static string[] ReadPieceIds(JsonValue root, string key, Ruleset? rules)
        {
            if (!root.Has(key))
            {
                return Array.Empty<string>();
            }
            var items = root.Array(key);
            var list = new string[items.Count];
            for (int i = 0; i < items.Count; i++)
            {
                string pieceId = DataIds.Require(items[i]);
                if (rules != null && rules.Terrain.Piece(pieceId) == null)
                {
                    throw new DataFormatException(
                        items[i].Path + ": unknown terrain piece \"" + pieceId + "\"."
                    );
                }
                list[i] = pieceId;
            }
            return list;
        }

        private static LevelPieceLimit[] ReadPieceLimits(
            JsonValue root,
            string[] allowedPieces,
            Ruleset? rules
        )
        {
            if (!root.Has("pieceLimits"))
            {
                return Array.Empty<LevelPieceLimit>();
            }
            var items = root.Array("pieceLimits");
            var list = new LevelPieceLimit[items.Count];
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                item.OnlyKeys("piece", "max");
                string pieceId = DataIds.Require(item["piece"]);
                if (rules != null && rules.Terrain.Piece(pieceId) == null)
                {
                    throw new DataFormatException(
                        item.Path + ": unknown terrain piece \"" + pieceId + "\"."
                    );
                }
                bool inAllowed = false;
                for (int k = 0; k < allowedPieces.Length; k++)
                {
                    if (string.Equals(allowedPieces[k], pieceId, StringComparison.Ordinal))
                    {
                        inAllowed = true;
                        break;
                    }
                }
                if (!inAllowed)
                {
                    throw new DataFormatException(
                        item.Path + ": piece \"" + pieceId + "\" must also appear in allowedPieces."
                    );
                }
                list[i] = new LevelPieceLimit(pieceId, item.Int("max", 0, 99));
            }
            return list;
        }

        private static LevelPowerEntry[] ReadPowerList(
            JsonValue root,
            string key,
            Ruleset? rules,
            bool allowMissingPower
        )
        {
            var items = root.Array(key);
            var list = new LevelPowerEntry[items.Count];
            for (int i = 0; i < items.Count; i++)
            {
                var entry = items[i];
                entry.OnlyKeys("power", "charges", "note");
                string powerId = DataIds.Require(entry["power"]);
                if (!allowMissingPower && rules != null && rules.Power(powerId) == null)
                {
                    throw new DataFormatException(
                        entry.Path + ": unknown power \"" + powerId + "\"."
                    );
                }
                int charges = entry.Int("charges", 1, 99);
                string note = entry.Has("note") ? entry.Str("note") : string.Empty;
                list[i] = new LevelPowerEntry(powerId, charges, allowMissingPower, note);
            }
            return list;
        }

        private static LevelOutcomeSpec ReadOutcome(JsonValue obj, MapData? map)
        {
            obj.OnlyKeys(
                "$comment",
                "variant",
                "sunsetTick",
                "armyRoutPermille",
                "objectivePolygonMm",
                "objectiveMinSoldiers",
                "objectiveHoldTicks"
            );
            string variantName = obj.Str("variant");
            LevelOutcomeVariant variant;
            if (string.Equals(variantName, "survival", StringComparison.Ordinal))
            {
                variant = LevelOutcomeVariant.Survival;
            }
            else if (string.Equals(variantName, "objective", StringComparison.Ordinal))
            {
                variant = LevelOutcomeVariant.Objective;
            }
            else
            {
                throw new DataFormatException(
                    obj.Path + ".variant: must be \"survival\" or \"objective\"."
                );
            }
            int sunset = obj.Has("sunsetTick")
                ? obj.Int("sunsetTick", 1, LevelOutcomeSpec.MaxSunsetTick)
                : LevelOutcomeSpec.DefaultSunsetTick;
            int routPermille = obj.Has("armyRoutPermille")
                ? obj.Int("armyRoutPermille", 1, 1_000)
                : LevelOutcomeSpec.DefaultArmyRoutPermille;
            int minSoldiers = obj.Has("objectiveMinSoldiers")
                ? obj.Int("objectiveMinSoldiers", 1, BattlePlan.MaxSoldiers)
                : LevelOutcomeSpec.DefaultObjectiveMinSoldiers;
            int holdTicks = obj.Has("objectiveHoldTicks")
                ? obj.Int("objectiveHoldTicks", 1, LevelOutcomeSpec.MaxSunsetTick)
                : LevelOutcomeSpec.DefaultObjectiveHoldTicks;
            int[]? polygon = null;
            if (variant == LevelOutcomeVariant.Objective)
            {
                var pts = obj.Array("objectivePolygonMm");
                if (pts.Count < 3 || pts.Count > LevelOutcomeSpec.MaxObjectivePoints)
                {
                    throw new DataFormatException(
                        obj.Path
                            + ".objectivePolygonMm: objective needs 3 to "
                            + LevelOutcomeSpec.MaxObjectivePoints
                            + " points."
                    );
                }
                polygon = new int[pts.Count * 2];
                for (int i = 0; i < pts.Count; i++)
                {
                    var pair = pts[i].Items;
                    if (pair.Count != 2)
                    {
                        throw new DataFormatException(pts[i].Path + ": point must be [xMm, yMm].");
                    }
                    long x = pair[0].AsInteger;
                    long y = pair[1].AsInteger;
                    if (map != null && (x < 0 || y < 0 || x >= map.WidthMm || y >= map.DepthMm))
                    {
                        throw new DataFormatException(pts[i].Path + ": point is off the map.");
                    }
                    polygon[2 * i] = (int)x;
                    polygon[2 * i + 1] = (int)y;
                }
            }
            return new LevelOutcomeSpec(
                variant,
                sunset,
                routPermille,
                polygon,
                minSoldiers,
                holdTicks
            );
        }

        private static LevelSideQuest[] ReadSideQuests(JsonValue root)
        {
            if (!root.Has("sideQuests"))
            {
                return Array.Empty<LevelSideQuest>();
            }
            var items = root.Array("sideQuests");
            var list = new LevelSideQuest[items.Count];
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                item.OnlyKeys("id", "description", "rule");
                SideQuestRule? rule = item.Has("rule") ? ReadSideQuestRule(item["rule"]) : null;
                list[i] = new LevelSideQuest(
                    DataIds.Require(item["id"]),
                    item.Str("description"),
                    rule
                );
            }
            return list;
        }

        private static SideQuestRule ReadSideQuestRule(JsonValue obj)
        {
            obj.OnlyKeys("kind", "target");
            string kindText = obj.Str("kind");
            SideQuestRuleKind kind = kindText switch
            {
                "max-defender-lost-permille" => SideQuestRuleKind.MaxDefenderLostPermille,
                "min-casts-unused" => SideQuestRuleKind.MinCastsUnused,
                "min-drowned-or-swept" => SideQuestRuleKind.MinDrownedOrSwept,
                "min-segments-failed" => SideQuestRuleKind.MinSegmentsFailed,
                "min-stampedes" => SideQuestRuleKind.MinStampedes,
                "max-objective-hold-ticks" => SideQuestRuleKind.MaxObjectiveHoldTicks,
                "decided-before-tick" => SideQuestRuleKind.DecidedBeforeTick,
                "min-riders-thrown" => SideQuestRuleKind.MinRidersThrown,
                _ => throw new DataFormatException(
                    obj.Path + ".kind: unknown side-quest rule \"" + kindText + "\"."
                ),
            };
            return new SideQuestRule(kind, obj.Int("target", 0, int.MaxValue));
        }

        private static string[] ReadFlags(JsonValue root)
        {
            if (!root.Has("teachingFlags"))
            {
                return Array.Empty<string>();
            }
            var items = root.Array("teachingFlags");
            var list = new string[items.Count];
            for (int i = 0; i < items.Count; i++)
            {
                list[i] = items[i].AsString;
            }
            return list;
        }
    }
}
