using System;
using System.Collections.Generic;
using GodGame.Sim.Rules.Json;

namespace GodGame.Sim.Rules
{
    /// <summary>
    /// Builds a <see cref="Ruleset"/> from rules files. The simulation reads no files itself: the host reads
    /// <c>data/rules/*.json</c> and passes (file name, text) pairs. v0 knows <c>unit-types.json</c> and
    /// <c>movement-classes.json</c>, <c>hazards.json</c>, <c>routes.json</c> and <c>fields.json</c>, and needs all
    /// five.
    /// </summary>
    public static class RulesetLoader
    {
        public const int UnitTypesVersion = 0;
        public const string UnitTypesFile = "unit-types.json";
        public const int MovementClassesVersion = 0;

        /// <summary>The slowest allowed refresh of field-driven costs: once every 10 s.</summary>
        private const int SimRefreshMaxTicks = 200;
        public const string MovementClassesFile = "movement-classes.json";
        public const int HazardsVersion = 0;
        public const string HazardsFile = "hazards.json";
        public const int RoutesVersion = 0;
        public const string RoutesFile = "routes.json";
        public const int FieldsVersion = 0;

        public const string PowersFile = "powers.json";

        public const string TerrainFile = "terrain.json";

        public const string CombatFile = "combat.json";

        public const string ProjectilesFile = "projectiles.json";

        public const string MoraleFile = "morale.json";

        public const string SpecialistsFile = "specialists.json";

        public const string LoadFile = "load.json";

        public const string LaunchesFile = "launches.json";

        /// <summary>Optional: rules without it have no herds (herd pieces are refused).</summary>
        public const string HerdsFile = "herds.json";

        public const int TerrainVersion = 0;

        public const int PowersVersion = 0;

        /// <summary>Ticks per field step (the simulation's 5 Hz fields): power timings are whole field steps.</summary>
        public const int FieldStepTicks = 4;

        /// <summary>
        /// Fields a power may write: only water, whose model takes outside additions at its own step (powers write before
        /// it). Other fields keep invariants their models own (outflows match depth, mud follows wetness).
        /// </summary>
        private static readonly string[] PowerWritableFields = { "water" };

        /// <summary>No cast may be queued later than an hour in (the plan's hard battle cap is 15 minutes).</summary>
        public const int MaxCastTick = 72_000;
        public const string FieldsFile = "fields.json";

        /// <summary>Costs fit a ushort with room for the impassable marker.</summary>
        public const int MaxCost = 10_000;

        /// <summary>20 m/s: a galloping horse is about 15.</summary>
        public const int MaxSpeedMmPerSecond = 20_000;

        /// <summary>Bodies from 10 cm to 5 m across the ground; the movement system's neighbour search assumes this.</summary>
        public const int MinRadiusMm = 100;

        public const int MaxRadiusMm = 2_500;

        /// <summary>No regiment, of any type, above this; the plan's army cap (10,000) still applies on top.</summary>
        public const int MaxRegimentSoldiers = 10_000;

        /// <summary>A formation is at most 1 km wide and deep, so squared distances across it stay far inside a long.</summary>
        public const int MaxFormationMm = 1_000_000;

        /// <summary>Field values in mm stay within ±10 km, like ground heights.</summary>
        public const int MaxFieldMm = 10_000_000;

        public const int MaxFields = 16;

        public static Ruleset Load(IReadOnlyList<KeyValuePair<string, string>> files)
        {
            if (files == null)
            {
                throw new ArgumentNullException(nameof(files));
            }
            var parsed = new List<KeyValuePair<string, JsonValue>>();
            JsonValue? unitTypesJson = null;
            JsonValue? movementJson = null;
            JsonValue? hazardsJson = null;
            JsonValue? routesJson = null;
            JsonValue? fieldsJson = null;
            JsonValue? powersJson = null;
            JsonValue? terrainJson = null;
            JsonValue? combatJson = null;
            JsonValue? projectilesJson = null;
            JsonValue? moraleJson = null;
            JsonValue? specialistsJson = null;
            JsonValue? loadJson = null;
            JsonValue? launchesJson = null;
            JsonValue? herdsJson = null;
            foreach (var file in files)
            {
                var value = JsonReader.Parse(file.Value, file.Key);
                parsed.Add(new KeyValuePair<string, JsonValue>(file.Key, value));
                if (string.Equals(file.Key, UnitTypesFile, StringComparison.Ordinal))
                {
                    unitTypesJson = value;
                }
                else if (string.Equals(file.Key, MovementClassesFile, StringComparison.Ordinal))
                {
                    movementJson = value;
                }
                else if (string.Equals(file.Key, HazardsFile, StringComparison.Ordinal))
                {
                    hazardsJson = value;
                }
                else if (string.Equals(file.Key, RoutesFile, StringComparison.Ordinal))
                {
                    routesJson = value;
                }
                else if (string.Equals(file.Key, FieldsFile, StringComparison.Ordinal))
                {
                    fieldsJson = value;
                }
                else if (string.Equals(file.Key, PowersFile, StringComparison.Ordinal))
                {
                    powersJson = value;
                }
                else if (string.Equals(file.Key, TerrainFile, StringComparison.Ordinal))
                {
                    terrainJson = value;
                }
                else if (string.Equals(file.Key, CombatFile, StringComparison.Ordinal))
                {
                    combatJson = value;
                }
                else if (string.Equals(file.Key, ProjectilesFile, StringComparison.Ordinal))
                {
                    projectilesJson = value;
                }
                else if (string.Equals(file.Key, MoraleFile, StringComparison.Ordinal))
                {
                    moraleJson = value;
                }
                else if (string.Equals(file.Key, SpecialistsFile, StringComparison.Ordinal))
                {
                    specialistsJson = value;
                }
                else if (string.Equals(file.Key, LoadFile, StringComparison.Ordinal))
                {
                    loadJson = value;
                }
                else if (string.Equals(file.Key, LaunchesFile, StringComparison.Ordinal))
                {
                    launchesJson = value;
                }
                else if (string.Equals(file.Key, HerdsFile, StringComparison.Ordinal))
                {
                    herdsJson = value;
                }
                else
                {
                    throw new DataFormatException(
                        file.Key + ": not a known rules file in ruleset v0."
                    );
                }
            }
            if (unitTypesJson == null)
            {
                throw new DataFormatException(UnitTypesFile + " is missing.");
            }
            if (movementJson == null)
            {
                throw new DataFormatException(MovementClassesFile + " is missing.");
            }
            if (hazardsJson == null)
            {
                throw new DataFormatException(HazardsFile + " is missing.");
            }
            if (routesJson == null)
            {
                throw new DataFormatException(RoutesFile + " is missing.");
            }
            if (fieldsJson == null)
            {
                throw new DataFormatException(FieldsFile + " is missing.");
            }
            if (powersJson == null)
            {
                throw new DataFormatException(PowersFile + " is missing.");
            }
            if (terrainJson == null)
            {
                throw new DataFormatException(TerrainFile + " is missing.");
            }
            if (combatJson == null || projectilesJson == null || moraleJson == null)
            {
                throw new DataFormatException(
                    (
                        combatJson == null ? CombatFile
                        : projectilesJson == null ? ProjectilesFile
                        : MoraleFile
                    ) + " is missing."
                );
            }

            bool placeholders = false;
            var unitTypes = ReadUnitTypes(unitTypesJson, ref placeholders);
            var movement = ReadMovementClasses(
                movementJson,
                ref placeholders,
                out int refresh,
                out int hysteresis
            );
            var hazards = ReadHazards(hazardsJson, ref placeholders);
            var routes = ReadRoutes(routesJson, ref placeholders);
            var fields = ReadFields(fieldsJson, ref placeholders);
            var powers = ReadPowers(powersJson, fields, ref placeholders, out int latestCastTick);
            if (loadJson == null)
            {
                throw new DataFormatException(LoadFile + " is missing.");
            }
            var structures = ReadStructures(loadJson, ref placeholders);
            var terrain = ReadTerrain(terrainJson, hazards, structures, ref placeholders);
            var combat = ReadCombat(combatJson, projectilesJson, ref placeholders);
            var morale = ReadMorale(moraleJson, ref placeholders);
            if (specialistsJson == null)
            {
                throw new DataFormatException(SpecialistsFile + " is missing.");
            }
            var specialists = ReadSpecialists(specialistsJson, ref placeholders);
            if (launchesJson == null)
            {
                throw new DataFormatException(LaunchesFile + " is missing.");
            }
            var launches = ReadLaunches(launchesJson, ref placeholders);
            ResolveUnitTypes(unitTypesJson, unitTypes, combat, specialists);
            var herds =
                herdsJson == null ? null : ReadHerds(herdsJson, unitTypes, ref placeholders);
            foreach (var movementClass in movement)
            {
                // The class's codes sweep at its most heavily armoured type's threshold (S2 2.1; brief 2026-10-09).
                int strictest = 1000;
                foreach (var type in unitTypes)
                {
                    if (type.MovementClass == movementClass.MovementClass)
                    {
                        strictest = System.Math.Min(strictest, type.SweptDepthSpeedPermille);
                    }
                }
                movementClass.StrictestSweptPermille = strictest;
            }
            return new Ruleset(
                unitTypes,
                movement,
                hazards,
                routes,
                fields,
                RulesetHash.Of(parsed),
                placeholders
            )
            {
                FieldCostRefreshTicks = refresh,
                FieldCostHysteresisPermille = hysteresis,
                Powers = powers,
                LatestCastTick = latestCastTick,
                Terrain = terrain,
                Combat = combat,
                Morale = morale,
                Specialists = specialists,
                Structures = structures,
                Launches = launches,
                Herds = herds,
            };
        }

        /// <summary>Herds and stampedes (<c>herds.json</c>, spec S2 section 11).</summary>
        private static HerdRules ReadHerds(
            JsonValue root,
            List<UnitTypeRules> types,
            ref bool placeholders
        )
        {
            root.OnlyKeys(
                "$comment",
                "version",
                "status",
                "animalType",
                "maxAnimalsPerMap",
                "grazeMmPerS",
                "waypointTicks",
                "drivenMmPerS",
                "drivenFearAtLeast",
                "fear",
                "agitationTicks",
                "stampede",
                "impact"
            );
            if (root.Int("version") != 0)
            {
                throw new DataFormatException(root.Path + ": version must be 0.");
            }
            placeholders |= ReadStatus(root);
            string animal = root.Str("animalType");
            UnitTypeRules? type = null;
            foreach (var t in types)
            {
                if (string.Equals(t.Id, animal, StringComparison.Ordinal))
                {
                    type = t;
                }
            }
            if (type == null || !type.IsAnimal)
            {
                throw new DataFormatException(
                    root.Path + ".animalType: an animal unit type (\"" + animal + "\")."
                );
            }
            var fear = root["fear"];
            fear.OnlyKeys("$comment", "thresholdFear", "fire", "strike", "drovers");
            var stampede = root["stampede"];
            stampede.OnlyKeys(
                "$comment",
                "speedMmPerS",
                "lookAheadMm",
                "turnStepCd",
                "downhillMinSlopePermille",
                "downhillArcCd",
                "downhillTurnCdPerS",
                "runMaxMm",
                "runMaxTicks"
            );
            var impact = root["impact"];
            impact.OnlyKeys(
                "$comment",
                "minAnimalSpeedMmPerS",
                "launchPermille",
                "trampleDamage",
                "trampleStunTicks",
                "victimCooldownTicks",
                "slowAfterHitPermille",
                "slowAfterHitTicks"
            );
            return new HerdRules
            {
                AnimalType = type,
                MaxAnimalsPerMap = root.Int("maxAnimalsPerMap", 1, 10_000),
                GrazeMmPerS = root.Int("grazeMmPerS", 0, 20_000),
                WaypointTicks = root.Int("waypointTicks", 1, 12_000),
                DrivenMmPerS = root.Int("drivenMmPerS", 0, 20_000),
                DrivenFearAtLeast = root.Int("drivenFearAtLeast", 1, 1_000),
                ThresholdFear = fear.Int("thresholdFear", 1, 1_000),
                Fire = ReadFear(fear["fire"]),
                Strike = ReadFear(fear["strike"]),
                Drovers = ReadFear(fear["drovers"]),
                AgitationTicks = root.Int("agitationTicks", 0, 12_000),
                StampedeMmPerS = stampede.Int("speedMmPerS", 1, 20_000),
                LookAheadMm = stampede.Int("lookAheadMm", 0, 100_000),
                TurnStepCd = stampede.Int("turnStepCd", 0, 18_000),
                DownhillMinSlopePermille = stampede.Int("downhillMinSlopePermille", 0, 100_000),
                DownhillArcCd = stampede.Int("downhillArcCd", 0, 18_000),
                DownhillTurnCdPerS = stampede.Int("downhillTurnCdPerS", 0, 36_000),
                RunMaxMm = stampede.Int("runMaxMm", 1, 10_000_000),
                RunMaxTicks = stampede.Int("runMaxTicks", 1, 72_000),
                MinImpactMmPerS = impact.Int("minAnimalSpeedMmPerS", 0, 20_000),
                LaunchPermille = impact.Int("launchPermille", 0, 1_000),
                TrampleDamage = impact.Int("trampleDamage", 0, 1_000_000),
                TrampleStunTicks = impact.Int("trampleStunTicks", 1, 12_000),
                VictimCooldownTicks = impact.Int("victimCooldownTicks", 1, 12_000),
                SlowAfterHitPermille = impact.Int("slowAfterHitPermille", 0, 1_000),
                SlowAfterHitTicks = impact.Int("slowAfterHitTicks", 0, 12_000),
            };
        }

        private static FearSourceRules ReadFear(JsonValue item)
        {
            item.OnlyKeys("$comment", "fear", "fullWithinMm", "zeroAtMm", "decayPerS");
            int full = item.Int("fullWithinMm", 0, 10_000_000);
            return new FearSourceRules(
                item.Int("fear", 0, 1_000),
                full,
                item.Int("zeroAtMm", full, 10_000_000),
                item.Has("decayPerS") ? item.Int("decayPerS", 0, 1_000) : 0
            );
        }

        private static MovementClassRules[] ReadMovementClasses(
            JsonValue root,
            ref bool placeholders,
            out int refreshTicks,
            out int hysteresisPermille
        )
        {
            root.OnlyKeys(
                "$comment",
                "version",
                "status",
                "fieldCostRefreshTicks",
                "fieldCostHysteresisPermille",
                "classes"
            );
            if (root.Int("version") != MovementClassesVersion)
            {
                throw new DataFormatException(root.Path + ": version must be 0.");
            }
            refreshTicks = root.Int("fieldCostRefreshTicks", 1, SimRefreshMaxTicks);
            hysteresisPermille = root.Int("fieldCostHysteresisPermille", 0, 1_000);
            placeholders |= ReadStatus(root);
            var classes = new MovementClassRules?[4];
            foreach (var item in root.Array("classes"))
            {
                item.OnlyKeys(
                    "$comment",
                    "id",
                    "baseCost",
                    "slopeCost",
                    "maxSlopePermille",
                    "water",
                    "mudSpeed"
                );
                var movementClass = ParseMovementClass(item["id"]);
                if (classes[(int)movementClass] != null)
                {
                    throw new DataFormatException(item.Path + ": the class is listed twice.");
                }
                classes[(int)movementClass] = new MovementClassRules(
                    movementClass,
                    item.Int("baseCost", 1, MaxCost),
                    item.Int("slopeCost", 0, MaxCost),
                    item.Int("maxSlopePermille", 0, 100_000),
                    ReadWaterResponse(item["water"]),
                    ReadCurve(item["mudSpeed"], 65_535)
                );
            }
            var result = new MovementClassRules[classes.Length];
            for (int i = 0; i < classes.Length; i++)
            {
                result[i] =
                    classes[i]
                    ?? throw new DataFormatException(
                        root.Path
                            + ": every movement class needs an entry (foot, horse, wheeled, water)."
                    );
            }
            return result;
        }

        private static WaterResponse ReadWaterResponse(JsonValue item)
        {
            item.OnlyKeys(
                "speed",
                "maxEnterDepthMm",
                "sweptDepthMm",
                "sweptDepthSpeed",
                "sweptMinDepthMm",
                "carriedPermille",
                "paddleMmPerS",
                "drowningTicks",
                "regainPermille"
            );
            return new WaterResponse(
                ReadCurve(item["speed"], 100_000),
                item.Int("maxEnterDepthMm", 0, 100_000),
                item.Int("sweptDepthMm", 1, 100_000),
                item.Int("sweptDepthSpeed", 0, 100_000_000),
                item.Int("sweptMinDepthMm", 0, 100_000)
            )
            {
                CarriedPermille = item.Int("carriedPermille", 0, 2_000),
                PaddleMmPerS = item.Int("paddleMmPerS", 0, 5_000),
                DrowningTicks = item.Int("drowningTicks", 1, 12_000),
                RegainPermille = item.Int("regainPermille", 1, 1_000),
            };
        }

        /// <summary>[[x, permille], …] with x ascending from at most <paramref name="maxX"/> and speeds 1 to 1000 ‰.</summary>
        private static SpeedCurve ReadCurve(JsonValue value, int maxX)
        {
            var points = value.Items;
            if (points.Count == 0 || points.Count > 32)
            {
                throw new DataFormatException(value.Path + ": 1 to 32 points.");
            }
            var x = new int[points.Count];
            var speed = new int[points.Count];
            for (int i = 0; i < points.Count; i++)
            {
                var pair = points[i].Items;
                if (pair.Count != 2)
                {
                    throw new DataFormatException(points[i].Path + ": a point is [x, permille].");
                }
                long px = pair[0].AsInteger;
                long ps = pair[1].AsInteger;
                if (px < 0 || px > maxX || ps < 1 || ps > 1_000 || (i > 0 && px <= x[i - 1]))
                {
                    throw new DataFormatException(
                        points[i].Path
                            + ": x must rise from 0 to "
                            + maxX
                            + ", speed 1 to 1000 permille."
                    );
                }
                x[i] = (int)px;
                speed[i] = (int)ps;
            }
            return new SpeedCurve(x, speed);
        }

        private static List<UnitTypeRules> ReadUnitTypes(JsonValue root, ref bool placeholders)
        {
            root.OnlyKeys("$comment", "version", "status", "unitTypes");
            if (root.Int("version") != UnitTypesVersion)
            {
                throw new DataFormatException(root.Path + ": version must be 0.");
            }
            placeholders |= ReadStatus(root);
            var list = new List<UnitTypeRules>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in root.Array("unitTypes"))
            {
                item.OnlyKeys(
                    "$comment",
                    "id",
                    "seats",
                    "action",
                    "actions",
                    "massKg",
                    "movementClass",
                    "health",
                    "morale",
                    "speedMmPerS",
                    "runMmPerS",
                    "radiusMm",
                    "moraleShockPermille",
                    "melee",
                    "meleeTakenPermille",
                    "arrowTakenPermille",
                    "projectile",
                    "sweptDepthSpeedPermille",
                    "crewType",
                    "crewPerEngine",
                    "crewToMove",
                    "crewToFire",
                    "crawlPermille",
                    "crewRadiusMm",
                    "slotRadiusMm",
                    "animal",
                    "charges",
                    "braces",
                    "formation"
                );
                string id = DataIds.Require(item["id"]);
                if (!seen.Add(id))
                {
                    throw new DataFormatException(item.Path + ": duplicate id \"" + id + "\".");
                }
                list.Add(
                    new UnitTypeRules(
                        list.Count,
                        id,
                        ParseMovementClass(item["movementClass"]),
                        item.Int("health", 1, 1_000_000),
                        item.Int("morale", 0, 1_000_000),
                        item.Int("speedMmPerS", 1, MaxSpeedMmPerSecond),
                        item.Int("radiusMm", MinRadiusMm, MaxRadiusMm),
                        ReadFormation(item["formation"])
                    )
                );
            }
            if (list.Count == 0)
            {
                throw new DataFormatException(root.Path + ": unitTypes is empty.");
            }
            return list;
        }

        /// <summary>The unit types' combat fields, read once the projectile table is known.</summary>
        private static void ResolveUnitTypes(
            JsonValue root,
            List<UnitTypeRules> types,
            CombatRules combat,
            SpecialistRules specialists
        )
        {
            var items = root.Array("unitTypes");
            for (int i = 0; i < types.Count; i++)
            {
                var item = items[i];
                var type = types[i];
                type.MassKg = item.Int("massKg", 1, 100_000);
                type.RunSpeedMmPerSecond = item.Int(
                    "runMmPerS",
                    type.SpeedMmPerSecond,
                    MaxSpeedMmPerSecond
                );
                type.MoraleShockPermille = item.Int("moraleShockPermille", 0, 10_000);
                type.MeleeTakenPermille = item.Int("meleeTakenPermille", 0, 10_000);
                type.ArrowTakenPermille = item.Int("arrowTakenPermille", 0, 10_000);
                if (item.Has("melee"))
                {
                    var melee = item["melee"];
                    melee.OnlyKeys("damage", "hitPermille", "intervalTicks", "reachMm");
                    type.Melee = new MeleeRules(
                        melee.Int("damage", 0, 1_000_000),
                        melee.Int("hitPermille", 0, 1_000),
                        melee.Int("intervalTicks", 1, 1_200),
                        melee.Int("reachMm", 0, 10_000)
                    );
                }
                if (item.Has("seats"))
                {
                    type.AttackerMay = false;
                    type.DefenderMay = false;
                    foreach (var seat in item.Array("seats"))
                    {
                        string name = seat.AsString;
                        if (string.Equals(name, "attacker", StringComparison.Ordinal))
                        {
                            type.AttackerMay = true;
                        }
                        else if (string.Equals(name, "defender", StringComparison.Ordinal))
                        {
                            type.DefenderMay = true;
                        }
                        else
                        {
                            throw new DataFormatException(seat.Path + ": attacker or defender.");
                        }
                    }
                }
                var actions = new List<string>();
                if (item.Has("action"))
                {
                    actions.Add(item.Str("action"));
                }
                if (item.Has("actions"))
                {
                    foreach (var a in item.Array("actions"))
                    {
                        actions.Add(a.AsString);
                    }
                }
                if (actions.Count > 2)
                {
                    // Brief 2026-10-10: one signature action, two at most.
                    throw new DataFormatException(
                        item.Path + ": a specialist has at most two actions."
                    );
                }
                foreach (var action in actions)
                {
                    bool known = false;
                    foreach (var id in specialists.ActionIds)
                    {
                        known |= string.Equals(id, action, StringComparison.Ordinal);
                    }
                    if (!known)
                    {
                        throw new DataFormatException(
                            item.Path + ": no action \"" + action + "\" in specialists.json."
                        );
                    }
                }
                if (actions.Count > 0)
                {
                    type.Action = actions[0];
                    type.Actions = actions.AsReadOnly();
                }
                if (item.Has("projectile"))
                {
                    string id = item.Str("projectile");
                    type.Projectile =
                        combat.Projectile(id)
                        ?? throw new DataFormatException(
                            item.Path + ": no projectile \"" + id + "\" in projectiles.json."
                        );
                }
                if (item.Has("sweptDepthSpeedPermille"))
                {
                    type.SweptDepthSpeedPermille = item.Int("sweptDepthSpeedPermille", 1, 10_000);
                }
                if (item.Has("slotRadiusMm"))
                {
                    type.SlotRadiusMm = item.Int("slotRadiusMm", 0, 100_000);
                }
                type.Charges = item.Has("charges") && item["charges"].AsBool;
                type.Braces = item.Has("braces") && item["braces"].AsBool;
                if (item.Has("animal"))
                {
                    type.IsAnimal = item["animal"].AsBool;
                    if (
                        type.IsAnimal && (type.AttackerMay || type.DefenderMay || item.Has("melee"))
                    )
                    {
                        // D6 and the brief: animals pick no side and never fight.
                        throw new DataFormatException(
                            item.Path + ": an animal has no seats and no melee."
                        );
                    }
                }
            }
            // Engines and their crews (S2 2.1, D4), once every type is known.
            for (int i = 0; i < types.Count; i++)
            {
                var item = items[i];
                var type = types[i];
                bool any =
                    item.Has("crewType")
                    || item.Has("crewPerEngine")
                    || item.Has("crewToMove")
                    || item.Has("crewToFire")
                    || item.Has("crawlPermille")
                    || item.Has("crewRadiusMm");
                if (!any)
                {
                    continue;
                }
                string crewId = item.Str("crewType");
                UnitTypeRules? crew = null;
                foreach (var other in types)
                {
                    if (string.Equals(other.Id, crewId, StringComparison.Ordinal))
                    {
                        crew = other;
                    }
                }
                if (
                    crew == null
                    || crew == type
                    || crew.MovementClass != MovementClass.Foot
                    || crew.Action != null
                )
                {
                    throw new DataFormatException(
                        item.Path
                            + ".crewType: another unit type, on foot, with no action (\""
                            + crewId
                            + "\")."
                    );
                }
                int perEngine = item.Int("crewPerEngine", 1, 64);
                int toMove = item.Int("crewToMove", 1, perEngine);
                type.Engine = new EngineRules(
                    crew,
                    perEngine,
                    toMove,
                    item.Has("crewToFire") ? item.Int("crewToFire", 1, perEngine) : 0,
                    item.Int("crawlPermille", 0, 1_000),
                    item.Int("crewRadiusMm", 1, 100_000)
                );
                if (type.Formation.MaxSoldiers > MaxEngines)
                {
                    throw new DataFormatException(
                        item.Path
                            + ".formation.maxSoldiers: an engine regiment has at most "
                            + MaxEngines
                            + " engines."
                    );
                }
            }
            foreach (var type in types)
            {
                if (type.Engine != null && type.Engine.CrewType.Engine != null)
                {
                    throw new DataFormatException(
                        root.Path + ": " + type.Id + "'s crew is itself an engine type."
                    );
                }
            }
        }

        /// <summary>An engine regiment's most engines or boats (the Pontoon Train's 8).</summary>
        public const int MaxEngines = 8;

        /// <summary>Charges and trampling (spec S2 10).</summary>
        private static ChargeRules ReadCharge(JsonValue c)
        {
            c.OnlyKeys(
                "$comment",
                "startMinMm",
                "startMaxMm",
                "blockedByMudAtLeast",
                "blockedByWaterMm",
                "speedMmPerS",
                "accelMmPerS2",
                "chargingMinMmPerS",
                "maxRunMm",
                "cooldownTicks",
                "rechargeSeparationMm",
                "deepMudStop",
                "contact",
                "braced",
                "braceHolds"
            );
            var stop = c["deepMudStop"];
            stop.OnlyKeys("$comment", "mudAtLeast", "waterAtLeastMm", "stunTicks");
            var contact = c["contact"];
            contact.OnlyKeys(
                "$comment",
                "targetsPerRider",
                "frontArcCd",
                "launchPermille",
                "trampleDamage",
                "trampleStunTicks",
                "afterContactMmPerS"
            );
            var braced = c["braced"];
            braced.OnlyKeys(
                "$comment",
                "maxSpeedMmPerS",
                "facingArcCd",
                "launchPermille",
                "riderDamagePerTarget"
            );
            var rules = new ChargeRules
            {
                StartMinMm = c.Int("startMinMm", 0, 1_000_000),
                StartMaxMm = c.Int("startMaxMm", 0, 1_000_000),
                BlockedByMudAtLeast = c.Int("blockedByMudAtLeast", 0, 65_535),
                BlockedByWaterMm = c.Int("blockedByWaterMm", 0, 100_000),
                SpeedMmPerS = c.Int("speedMmPerS", 1, 50_000),
                AccelMmPerS2 = c.Int("accelMmPerS2", 1, 100_000),
                ChargingMinMmPerS = c.Int("chargingMinMmPerS", 0, 50_000),
                MaxRunMm = c.Int("maxRunMm", 0, 1_000_000),
                CooldownTicks = c.Int("cooldownTicks", 0, 72_000),
                RechargeSeparationMm = c.Int("rechargeSeparationMm", 0, 1_000_000),
                StopMudAtLeast = stop.Int("mudAtLeast", 0, 65_535),
                StopWaterAtLeastMm = stop.Int("waterAtLeastMm", 0, 100_000),
                StopStunTicks = stop.Int("stunTicks", 1, 72_000),
                TargetsPerRider = contact.Int("targetsPerRider", 0, 16),
                FrontArcCd = contact.Int("frontArcCd", 0, 18_000),
                LaunchPermille = contact.Int("launchPermille", 0, 1_000),
                TrampleDamage = contact.Int("trampleDamage", 0, 100_000),
                TrampleStunTicks = contact.Int("trampleStunTicks", 1, 72_000),
                AfterContactMmPerS = contact.Int("afterContactMmPerS", 0, 50_000),
                BracedMaxSpeedMmPerS = braced.Int("maxSpeedMmPerS", 0, 50_000),
                BracedFacingArcCd = braced.Int("facingArcCd", 0, 18_000),
                BracedLaunchPermille = braced.Int("launchPermille", 0, 1_000),
                RiderDamagePerTarget = braced.Int("riderDamagePerTarget", 0, 100_000),
                BraceHolds = c.Has("braceHolds") && c["braceHolds"].AsBool,
            };
            if (rules.StartMinMm > rules.StartMaxMm || rules.ChargingMinMmPerS > rules.SpeedMmPerS)
            {
                throw new DataFormatException(
                    c.Path
                        + ": startMinMm must not exceed startMaxMm, nor chargingMinMmPerS the charge speed."
                );
            }
            return rules;
        }

        private static CombatRules ReadCombat(
            JsonValue root,
            JsonValue projectilesRoot,
            ref bool placeholders
        )
        {
            root.OnlyKeys(
                "$comment",
                "version",
                "status",
                "melee",
                "volley",
                "regimentTargeting",
                "order",
                "smallRegimentsBlockCasts",
                "smallRegimentSoldiers",
                "charge"
            );
            if (root.Int("version") != 0)
            {
                throw new DataFormatException(root.Path + ": version must be 0.");
            }
            placeholders |= ReadStatus(root);
            var melee = root["melee"];
            melee.OnlyKeys("$comment", "engagedSpeedPermille");
            var volley = root["volley"];
            volley.OnlyKeys("$comment", "impactRadiusMm", "closeRangePermille");
            var targeting = root["regimentTargeting"];
            targeting.OnlyKeys(
                "$comment",
                "attackerEngageMm",
                "defenderEngageMm",
                "rangedFallbackTriggerMm",
                "rangedFallbackMm",
                "rangedFallbackCooldownTicks"
            );

            projectilesRoot.OnlyKeys("$comment", "version", "status", "projectiles");
            if (projectilesRoot.Int("version") != 0)
            {
                throw new DataFormatException(projectilesRoot.Path + ": version must be 0.");
            }
            placeholders |= ReadStatus(projectilesRoot);
            var projectiles = new List<ProjectileRules>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in projectilesRoot.Array("projectiles"))
            {
                p.OnlyKeys(
                    "$comment",
                    "id",
                    "rangeMm",
                    "flightTicksAtRange",
                    "windPermillePerMPerS",
                    "windClampMinPermille",
                    "windClampMaxPermille",
                    "heightGainPerMm",
                    "heightGainCapMm",
                    "hitNearPermille",
                    "hitFarPermille",
                    "damage",
                    "reloadTicks",
                    "ammo",
                    "minRangeMm",
                    "scatterNearMm",
                    "scatterFarMm",
                    "crushRadiusMm",
                    "launchRadiusMm"
                );
                string id = DataIds.Require(p["id"]);
                if (!ids.Add(id))
                {
                    throw new DataFormatException(p.Path + ": the projectile is listed twice.");
                }
                int clampMin = p.Int("windClampMinPermille", 0, 1_000);
                projectiles.Add(
                    new ProjectileRules(
                        id,
                        p.Int("rangeMm", 1, 2_000_000),
                        p.Int("flightTicksAtRange", 1, 1_200),
                        p.Int("windPermillePerMPerS", 0, 1_000),
                        clampMin,
                        p.Int("windClampMaxPermille", 1_000, 10_000),
                        p.Int("heightGainPerMm", 0, 100),
                        p.Int("heightGainCapMm", 0, 1_000_000),
                        p.Int("hitNearPermille", 0, 1_000),
                        p.Int("hitFarPermille", 0, 1_000),
                        p.Int("damage", 0, 1_000_000),
                        p.Int("reloadTicks", 1, 12_000),
                        p.Int("ammo", 0, 10_000)
                    )
                );
                var added = projectiles[projectiles.Count - 1];
                if (p.Has("minRangeMm"))
                {
                    added.MinRangeMm = p.Int("minRangeMm", 0, added.RangeMm);
                }
                if (p.Has("crushRadiusMm") || p.Has("launchRadiusMm"))
                {
                    // S2 6.4: a stone crushes and launches where it lands instead of hitting soldiers.
                    added.ScatterNearMm = p.Int("scatterNearMm", 0, 1_000_000);
                    added.ScatterFarMm = p.Int("scatterFarMm", added.ScatterNearMm, 1_000_000);
                    added.CrushRadiusMm = p.Int("crushRadiusMm", 0, 100_000);
                    added.LaunchRadiusMm = p.Int("launchRadiusMm", added.CrushRadiusMm, 100_000);
                    added.IsStone = true;
                }
                else if (p.Has("scatterNearMm") || p.Has("scatterFarMm"))
                {
                    throw new DataFormatException(p.Path + ": scatter belongs to a stone.");
                }
            }
            var combat = new CombatRules(
                melee.Int("engagedSpeedPermille", 0, 1_000),
                volley.Int("impactRadiusMm", 0, 1_000_000),
                volley.Int("closeRangePermille", 0, 1_000),
                targeting.Int("attackerEngageMm", 0, 1_000_000),
                targeting.Int("defenderEngageMm", 0, 1_000_000),
                targeting.Int("rangedFallbackTriggerMm", 0, 1_000_000),
                targeting.Int("rangedFallbackMm", 0, 1_000_000),
                targeting.Int("rangedFallbackCooldownTicks", 0, 72_000),
                projectiles.AsReadOnly()
            );
            if (root.Has("order"))
            {
                var order = root["order"];
                order.OnlyKeys("$comment", "openSpacingPermille", "openArrowHitsPermille");
                combat.OpenSpacingPermille = order.Int("openSpacingPermille", 1_000, 10_000);
                combat.OpenArrowHitsPermille = order.Int("openArrowHitsPermille", 0, 1_000);
            }
            if (root.Has("charge"))
            {
                combat.Charge = ReadCharge(root["charge"]);
            }
            if (root.Has("smallRegimentsBlockCasts") != root.Has("smallRegimentSoldiers"))
            {
                throw new DataFormatException(
                    root.Path + ": smallRegimentsBlockCasts and smallRegimentSoldiers go together."
                );
            }
            if (root.Has("smallRegimentsBlockCasts"))
            {
                combat.SmallRegimentsBlockCasts = root["smallRegimentsBlockCasts"].AsBool;
                combat.SmallRegimentSoldiers = root.Int("smallRegimentSoldiers", 0, 100_000);
            }
            return combat;
        }

        /// <summary>Launches (<c>launches.json</c>, spec S2 section 9).</summary>
        private static LaunchRules ReadLaunches(JsonValue root, ref bool placeholders)
        {
            root.OnlyKeys(
                "$comment",
                "version",
                "status",
                "gravityMmPerS2",
                "spinMinCdPerS",
                "spinMaxCdPerS",
                "spreadHeadingCd",
                "spreadSpeedPermille",
                "sources",
                "landings",
                "knockDown",
                "previewCellMm"
            );
            if (root.Int("version") != 0)
            {
                throw new DataFormatException(root.Path + ": version must be 0.");
            }
            placeholders |= ReadStatus(root);
            int spinMin = root.Int("spinMinCdPerS", 0, 3_600_000);
            var sources = new List<LaunchSourceRules>();
            foreach (var item in root.Array("sources"))
            {
                item.OnlyKeys("$comment", "id", "horizontalMmPerS", "verticalMmPerS", "heading");
                string id = item.Str("id");
                foreach (var other in sources)
                {
                    if (string.Equals(other.Id, id, StringComparison.Ordinal))
                    {
                        throw new DataFormatException(
                            item.Path + ": launch source \"" + id + "\" appears twice."
                        );
                    }
                }
                string heading = item.Str("heading");
                LaunchHeading h =
                    heading == "rider" ? LaunchHeading.Rider
                    : heading == "herd-run" ? LaunchHeading.HerdRun
                    : heading == "away-from-trunk" ? LaunchHeading.AwayFromTrunk
                    : heading == "away-from-impact" ? LaunchHeading.AwayFromImpact
                    : heading == "seeded" ? LaunchHeading.Seeded
                    : throw new DataFormatException(
                        item.Path + ": unknown launch heading \"" + heading + "\"."
                    );
                sources.Add(
                    new LaunchSourceRules(
                        sources.Count,
                        id,
                        item.Int("horizontalMmPerS", 0, 50_000),
                        item.Int("verticalMmPerS", 1, 50_000),
                        h
                    )
                );
            }
            if (sources.Count > 64)
            {
                throw new DataFormatException(root.Path + ": at most 64 launch sources.");
            }
            bool collapse = false;
            foreach (var source in sources)
            {
                collapse |= string.Equals(source.Id, "collapse", StringComparison.Ordinal);
            }
            if (!collapse)
            {
                // A failed bridge segment launches its units with it (S2 8.4).
                throw new DataFormatException(
                    root.Path + ": the \"collapse\" launch source is missing."
                );
            }
            var landings = root["landings"];
            landings.OnlyKeys(
                "$comment",
                "ground",
                "ice",
                "shallowWater",
                "fringe",
                "hardFall",
                "hardBlocker"
            );
            LandingRules Landing(string key, params string[] extra)
            {
                var item = landings[key];
                var keys = new List<string> { "$comment", "damage", "stunTicks" };
                keys.AddRange(extra);
                item.OnlyKeys(keys.ToArray());
                return new LandingRules(
                    item.Int("damage", 0, 1_000_000),
                    item.Int("stunTicks", 1, 1_200)
                );
            }
            var knock = root["knockDown"];
            knock.OnlyKeys("$comment", "radiusMm", "staggerTicks");
            return new LaunchRules
            {
                GravityMmPerS2 = root.Int("gravityMmPerS2", 1, 100_000),
                SpinMinCdPerS = spinMin,
                SpinMaxCdPerS = root.Int("spinMaxCdPerS", spinMin, 3_600_000),
                SpreadHeadingCd = root.Int("spreadHeadingCd", 0, 18_000),
                SpreadSpeedPermille = root.Int("spreadSpeedPermille", 0, 900),
                Sources = sources,
                Ground = Landing("ground"),
                Ice = Landing("ice"),
                ShallowWater = Landing("shallowWater"),
                Fringe = Landing("fringe", "withinMm"),
                FringeMm = landings["fringe"].Int("withinMm", 0, 10_000),
                HardFall = Landing("hardFall", "dropMm"),
                HardFallDropMm = landings["hardFall"].Int("dropMm", 1, 1_000_000),
                HardBlocker = Landing("hardBlocker"),
                KnockDownRadiusMm = knock.Int("radiusMm", 0, 10_000),
                KnockDownTicks = knock.Int("staggerTicks", 1, 1_200),
                PreviewCellMm = root.Int("previewCellMm", 100, 100_000),
            };
        }

        private static StructureRules ReadStructures(JsonValue root, ref bool placeholders)
        {
            root.OnlyKeys(
                "$comment",
                "version",
                "status",
                "failChecks",
                "stages",
                "neighbourLossPermille",
                "iceNeighbourLossPermille",
                "iceSpeedPermille",
                "coldDrowningTicks",
                "kinds"
            );
            if (root.Int("version") != 0)
            {
                throw new DataFormatException(root.Path + ": version must be 0.");
            }
            placeholders |= ReadStatus(root);
            var stages = root["stages"];
            stages.OnlyKeys(
                "$comment",
                "creakPermille",
                "crackPermille",
                "sagPermille",
                "stageHysteresisPermille"
            );
            var ice = root["iceSpeedPermille"];
            ice.OnlyKeys("foot", "horse", "wheeled");
            var cold = root["coldDrowningTicks"];
            cold.OnlyKeys("foot", "horse", "wheeled");
            int creak = stages.Int("creakPermille", 1, 1_000);
            int crack = stages.Int("crackPermille", creak, 1_000);
            var result = new StructureRules
            {
                FailChecks = root.Int("failChecks", 1, 100),
                CreakPermille = creak,
                CrackPermille = crack,
                SagPermille = stages.Int("sagPermille", crack, 1_000),
                StageHysteresisPermille = stages.Int("stageHysteresisPermille", 0, 500),
                NeighbourLossPermille = root.Int("neighbourLossPermille", 0, 1_000),
                IceNeighbourLossPermille = root.Int("iceNeighbourLossPermille", 0, 1_000),
                IceSpeedPermille = new[]
                {
                    ice.Int("foot", 0, 1_000),
                    ice.Int("horse", 0, 1_000),
                    ice.Int("wheeled", 0, 1_000),
                },
                ColdDrowningTicks = new[]
                {
                    cold.Int("foot", 1, 72_000),
                    cold.Int("horse", 1, 72_000),
                    cold.Int("wheeled", 1, 72_000),
                },
            };
            var kinds = new List<StructureKindRules>();
            foreach (var item in root.Array("kinds"))
            {
                item.OnlyKeys(
                    "$comment",
                    "id",
                    "material",
                    "segmentCellsAlong",
                    "patchCells",
                    "minWidthMm",
                    "maxWidthMm",
                    "strengthKgPerM2",
                    "iceKgPerM2PerMm",
                    "minThicknessMm",
                    "maxThicknessMm",
                    "classes",
                    "widthCells",
                    "floats",
                    "groundedDepthMm",
                    "afloatDepthMm",
                    "groundedPermille",
                    "surgeFlowMmPerS",
                    "surgeTicks"
                );
                string id = DataIds.Require(item["id"]);
                if (result.Kind(id) != null || kinds.Exists(k => k.Id == id))
                {
                    throw new DataFormatException(item.Path + ": the kind is listed twice.");
                }
                var kind = new StructureKindRules(kinds.Count, id)
                {
                    Material = DataIds.Require(item["material"]),
                };
                if (kind.IsIce)
                {
                    kind.PatchCells = item.Int("patchCells", 1, 64);
                    kind.IceKgPerM2PerMm = item.Int("iceKgPerM2PerMm", 1, 1_000);
                    kind.MinThicknessMm = item.Int("minThicknessMm", 1, 10_000);
                    kind.MaxThicknessMm = item.Int("maxThicknessMm", kind.MinThicknessMm, 10_000);
                }
                else
                {
                    kind.SegmentCellsAlong = item.Int("segmentCellsAlong", 1, 64);
                    kind.StrengthKgPerM2 = item.Int("strengthKgPerM2", 1, 100_000);
                    if (item.Has("widthCells"))
                    {
                        kind.WidthCells = item.Int("widthCells", 1, 15);
                    }
                    if (item.Has("floats"))
                    {
                        kind.Floats = item["floats"].AsBool;
                        kind.GroundedDepthMm = item.Int("groundedDepthMm", 0, 100_000);
                        kind.AfloatDepthMm = item.Int(
                            "afloatDepthMm",
                            kind.GroundedDepthMm,
                            100_000
                        );
                        kind.GroundedPermille = item.Int("groundedPermille", 0, 1_000);
                        kind.SurgeFlowMmPerS = item.Int("surgeFlowMmPerS", 1, 100_000);
                        kind.SurgeTicks = item.Int("surgeTicks", 1, 72_000);
                    }
                    if (item.Has("minWidthMm"))
                    {
                        kind.MinWidthMm = item.Int("minWidthMm", 1, 100_000);
                        kind.MaxWidthMm = item.Int("maxWidthMm", kind.MinWidthMm, 100_000);
                    }
                }
                foreach (var c in item.Array("classes"))
                {
                    var movementClass = ParseMovementClass(c);
                    if (movementClass == MovementClass.Water)
                    {
                        throw new DataFormatException(c.Path + ": decks carry land classes.");
                    }
                    kind.ClassMask |= 1 << (int)movementClass;
                }
                kinds.Add(kind);
            }
            result.Kinds = kinds.AsReadOnly();
            return result;
        }

        private static SpecialistRules ReadSpecialists(JsonValue root, ref bool placeholders)
        {
            root.OnlyKeys("$comment", "version", "status", "common", "actions");
            if (root.Int("version") != 0)
            {
                throw new DataFormatException(root.Path + ": version must be 0.");
            }
            placeholders |= ReadStatus(root);
            var common = root["common"];
            common.OnlyKeys(
                "$comment",
                "pauseWhenEnemyWithinMm",
                "fallBackMm",
                "resumeAfterClearTicks"
            );
            var result = new SpecialistRules
            {
                Common = new SpecialistCommonRules
                {
                    PauseWhenEnemyWithinMm = common.Int("pauseWhenEnemyWithinMm", 0, 1_000_000),
                    FallBackMm = common.Int("fallBackMm", 0, 1_000_000),
                    ResumeAfterClearTicks = common.Int("resumeAfterClearTicks", 0, 72_000),
                },
            };
            var ids = new List<string>();
            foreach (var action in root.Array("actions"))
            {
                string id = DataIds.Require(action["id"]);
                if (ids.Contains(id))
                {
                    throw new DataFormatException(action.Path + ": the action is listed twice.");
                }
                ids.Add(id);
                switch (id)
                {
                    case "dig-ditch":
                        action.OnlyKeys(
                            "$comment",
                            "id",
                            "maxPoints",
                            "withinZoneMm",
                            "startWithinMm",
                            "mmPer10Soldiers",
                            "ditchDepthMm",
                            "bermCells",
                            "bankHeightMm",
                            "sectionCellsAlong",
                            "ticksPerSection",
                            "minRatePermille"
                        );
                        result.DigDitch = new DigDitchRules
                        {
                            MaxPoints = action.Int("maxPoints", 2, 16),
                            WithinZoneMm = action.Int("withinZoneMm", 0, 1_000_000),
                            StartWithinMm = action.Int("startWithinMm", 0, 1_000_000),
                            MmPer10Soldiers = action.Int("mmPer10Soldiers", 1, 1_000_000),
                            DitchDepthMm = action.Int("ditchDepthMm", 1, 100_000),
                            BermCells = action.Int("bermCells", 0, 8),
                            BankHeightMm = action.Int("bankHeightMm", 0, 100_000),
                            SectionCellsAlong = action.Int("sectionCellsAlong", 1, 64),
                            TicksPerSection = action.Int("ticksPerSection", 1, 72_000),
                            MinRatePermille = action.Int("minRatePermille", 1, 1_000),
                        };
                        break;
                    case "fill-crossing":
                        action.OnlyKeys(
                            "$comment",
                            "id",
                            "aheadMm",
                            "belowRimMm",
                            "mudAtLeast",
                            "waterMinMm",
                            "waterMaxMm",
                            "widthCells",
                            "maxLengthCells",
                            "bundleRaiseMm",
                            "ticksPerBundle",
                            "washoutDepthSpeed",
                            "washoutTicks",
                            "washoutLossMm"
                        );
                        int waterMin = action.Int("waterMinMm", 0, 100_000);
                        result.FillCrossing = new FillCrossingRules
                        {
                            AheadMm = action.Int("aheadMm", 0, 1_000_000),
                            BelowRimMm = action.Int("belowRimMm", 1, 100_000),
                            MudAtLeast = action.Int("mudAtLeast", 0, 65_535),
                            WaterMinMm = waterMin,
                            WaterMaxMm = action.Int("waterMaxMm", waterMin, 100_000),
                            WidthCells = action.Int("widthCells", 1, 15),
                            MaxLengthCells = action.Int("maxLengthCells", 1, 256),
                            BundleRaiseMm = action.Int("bundleRaiseMm", 1, 100_000),
                            TicksPerBundle = action.Int("ticksPerBundle", 1, 1_200),
                            WashoutDepthSpeed = action.Int("washoutDepthSpeed", 1, 100_000_000),
                            WashoutTicks = action.Int("washoutTicks", 1, 72_000),
                            WashoutLossMm = action.Int("washoutLossMm", 0, 100_000),
                        };
                        break;
                    case "bridgework":
                        action.OnlyKeys(
                            "$comment",
                            "id",
                            "maxGapMm",
                            "aheadMm",
                            "ticksPerSegment",
                            "timberMmPerSegment",
                            "repairWithinMm",
                            "repairBelowPermille",
                            "repairPermillePerS",
                            "repairUpToPermille",
                            "timberMmPer250Permille",
                            "timberMmPer40Soldiers"
                        );
                        result.Bridgework = new BridgeworkRules
                        {
                            MaxGapMm = action.Int("maxGapMm", 1, 1_000_000),
                            AheadMm = action.Int("aheadMm", 0, 1_000_000),
                            TicksPerSegment = action.Int("ticksPerSegment", 1, 72_000),
                            TimberMmPerSegment = action.Int("timberMmPerSegment", 1, 1_000_000),
                            RepairWithinMm = action.Int("repairWithinMm", 0, 1_000_000),
                            RepairBelowPermille = action.Int("repairBelowPermille", 0, 1_000),
                            RepairPermillePerS = action.Int("repairPermillePerS", 1, 1_000),
                            RepairUpToPermille = action.Int("repairUpToPermille", 0, 1_000),
                            TimberMmPer250Permille = action.Int(
                                "timberMmPer250Permille",
                                0,
                                1_000_000
                            ),
                            TimberMmPer40Soldiers = action.Int(
                                "timberMmPer40Soldiers",
                                0,
                                10_000_000
                            ),
                        };
                        break;
                    case "lay-pontoon":
                        action.OnlyKeys(
                            "$comment",
                            "id",
                            "aheadMm",
                            "closedDepthMm",
                            "ticksPerSegment",
                            "segmentsPerBoat"
                        );
                        result.LayPontoon = new LayPontoonRules
                        {
                            AheadMm = action.Int("aheadMm", 0, 1_000_000),
                            ClosedDepthMm = action.Int("closedDepthMm", 1, 100_000),
                            TicksPerSegment = action.Int("ticksPerSegment", 1, 72_000),
                            SegmentsPerBoat = action.Int("segmentsPerBoat", 1, 64),
                        };
                        break;
                    case "meter-crossing":
                        action.OnlyKeys(
                            "$comment",
                            "id",
                            "aheadMm",
                            "holdingLineMm",
                            "idleEndsTicks",
                            "fileWidthPermille",
                            "crossings"
                        );
                        result.MeterCrossing = new MeterCrossingRules
                        {
                            AheadMm = action.Int("aheadMm", 0, 1_000_000),
                            HoldingLineMm = action.Int("holdingLineMm", 0, 1_000_000),
                            IdleEndsTicks = action.Int("idleEndsTicks", 1, 1_000_000),
                            FileWidthPermille = action.Int("fileWidthPermille", 1, 100_000),
                            Crossings = action.Int("crossings", 1, 64),
                        };
                        break;
                    case "clear-blocker":
                        action.OnlyKeys(
                            "$comment",
                            "id",
                            "withinMm",
                            "nearPathMm",
                            "boulderTicks",
                            "ticksPer40Soldiers"
                        );
                        result.ClearBlocker = new ClearBlockerRules
                        {
                            WithinMm = action.Int("withinMm", 0, 1_000_000),
                            NearPathMm = action.Int("nearPathMm", 0, 100_000),
                            BoulderTicks = action.Int("boulderTicks", 1, 72_000),
                            TicksPer40Soldiers = action.Int("ticksPer40Soldiers", 0, 1_000_000),
                        };
                        break;
                    case "drive-herd":
                        action.OnlyKeys(
                            "$comment",
                            "id",
                            "aheadMm",
                            "nearPathMm",
                            "clearOfPathMm",
                            "holdTicks",
                            "standOffMm",
                            "attackerJobs",
                            "defenderJobs",
                            "scatterWithinMm",
                            "scatterTicks",
                            "releaseWithinMm"
                        );
                        result.DriveHerd = new DriveHerdRules
                        {
                            AheadMm = action.Int("aheadMm", 0, 1_000_000),
                            NearPathMm = action.Int("nearPathMm", 0, 1_000_000),
                            ClearOfPathMm = action.Int("clearOfPathMm", 0, 1_000_000),
                            HoldTicks = action.Int("holdTicks", 0, 72_000),
                            StandOffMm = action.Int("standOffMm", 0, 1_000_000),
                            AttackerJobs = action.Int("attackerJobs", 0, 64),
                            DefenderJobs = action.Int("defenderJobs", 0, 64),
                            ScatterWithinMm = action.Int("scatterWithinMm", 0, 1_000_000),
                            ScatterTicks = action.Int("scatterTicks", 0, 72_000),
                            ReleaseWithinMm = action.Int("releaseWithinMm", 0, 1_000_000),
                        };
                        break;
                    default:
                        throw new DataFormatException(
                            action.Path
                                + ".id: dig-ditch, fill-crossing, bridgework, clear-blocker, lay-pontoon, meter-crossing or drive-herd."
                        );
                }
            }
            result.ActionIds = ids.AsReadOnly();
            return result;
        }

        private static MoraleRules ReadMorale(JsonValue root, ref bool placeholders)
        {
            root.OnlyKeys(
                "$comment",
                "version",
                "status",
                "start",
                "routBelow",
                "ownLossFactor",
                "nearMm",
                "farMm",
                "nearbyLossFactor",
                "nearbyLossCap",
                "friendRoutingPerS",
                "friendWipedOnce",
                "enemyRoutingPerS",
                "recoveryPerS",
                "recoveryQuietTicks",
                "rally",
                "wipedBelowPermille"
            );
            if (root.Int("version") != 0)
            {
                throw new DataFormatException(root.Path + ": version must be 0.");
            }
            placeholders |= ReadStatus(root);
            var rally = root["rally"];
            rally.OnlyKeys(
                "$comment",
                "times",
                "noEnemyWithinMm",
                "safeTicks",
                "awayFromLethalMm",
                "moraleAfter"
            );
            int start = root.Int("start", 1, 1_000_000);
            return new MoraleRules
            {
                Start = start,
                RoutBelow = root.Int("routBelow", 0, start),
                OwnLossFactor = root.Int("ownLossFactor", 0, 1_000_000),
                NearMm = root.Int("nearMm", 0, 1_000_000),
                FarMm = root.Int("farMm", 0, 1_000_000),
                NearbyLossFactor = root.Int("nearbyLossFactor", 0, 1_000_000),
                NearbyLossCap = root.Int("nearbyLossCap", 0, start),
                FriendRoutingPerS = root.Int("friendRoutingPerS", 0, start),
                FriendWipedOnce = root.Int("friendWipedOnce", 0, start),
                EnemyRoutingPerS = root.Int("enemyRoutingPerS", 0, start),
                RecoveryPerS = root.Int("recoveryPerS", 0, start),
                RecoveryQuietTicks = root.Int("recoveryQuietTicks", 0, 72_000),
                RallyTimes = rally.Int("times", 0, 100),
                RallyNoEnemyWithinMm = rally.Int("noEnemyWithinMm", 0, 1_000_000),
                RallySafeTicks = rally.Int("safeTicks", 0, 72_000),
                RallyAwayFromLethalMm = rally.Int("awayFromLethalMm", 0, 1_000_000),
                RallyMorale = rally.Int("moraleAfter", 0, start),
                WipedBelowPermille = root.Int("wipedBelowPermille", 0, 1_000),
            };
        }

        /// <summary>Field units the data rules allow, with their value ranges.</summary>
        private static bool UnitRange(string unit, out int min, out int max)
        {
            switch (unit)
            {
                case "mm":
                    min = -MaxFieldMm;
                    max = MaxFieldMm;
                    return true;
                case "scale":
                    min = 0;
                    max = 65_535;
                    return true;
                case "centidegrees":
                    min = -10_000;
                    max = 10_000;
                    return true;
                case "cmPerS":
                    min = -10_000;
                    max = 10_000;
                    return true;
                case "code":
                    min = 0;
                    max = 0xFF_FFFF;
                    return true;
                case "um":
                case "umPerS":
                    min = -1_000_000_000;
                    max = 1_000_000_000;
                    return true;
                default:
                    min = max = 0;
                    return false;
            }
        }

        private static FieldRules ReadFields(JsonValue root, ref bool placeholders)
        {
            root.OnlyKeys(
                "$comment",
                "version",
                "status",
                "tileCells",
                "sleepAfterSteps",
                "fields",
                "interactions",
                "water",
                "ground"
            );
            if (root.Int("version") != FieldsVersion)
            {
                throw new DataFormatException(root.Path + ": version must be 0.");
            }
            placeholders |= ReadStatus(root);
            var fields = new List<FieldDefinition>();
            foreach (var item in root.Array("fields"))
            {
                item.OnlyKeys("$comment", "id", "unit", "min", "max", "initial");
                string id = DataIds.Require(item["id"]);
                foreach (var existing in fields)
                {
                    if (string.Equals(existing.Id, id, StringComparison.Ordinal))
                    {
                        throw new DataFormatException(
                            item.Path + ": duplicate field \"" + id + "\"."
                        );
                    }
                }
                string unit = item.Str("unit");
                if (!UnitRange(unit, out int lowest, out int highest))
                {
                    throw new DataFormatException(
                        item.Path + ": unit must be mm, um, umPerS, scale, centidegrees or cmPerS."
                    );
                }
                int min = item.Int("min", lowest, highest);
                int max = item.Int("max", lowest, highest);
                if (max < min)
                {
                    throw new DataFormatException(item.Path + ": max is below min.");
                }
                fields.Add(
                    new FieldDefinition(
                        fields.Count,
                        id,
                        unit,
                        min,
                        max,
                        item.Int("initial", min, max)
                    )
                );
            }
            if (fields.Count > MaxFields)
            {
                throw new DataFormatException(root.Path + ": at most 16 fields.");
            }
            var rules = new FieldRules(
                root.Int("tileCells", 4, 64),
                root.Int("sleepAfterSteps", 1, 100),
                fields,
                new List<FieldInteraction>(),
                null
            );
            var interactions = new List<FieldInteraction>();
            foreach (var item in root.Array("interactions"))
            {
                item.OnlyKeys("$comment", "id", "source", "target", "rate", "threshold");
                string id = DataIds.Require(item["id"]);
                if (interactions.Exists(r => string.Equals(r.Id, id, StringComparison.Ordinal)))
                {
                    throw new DataFormatException(
                        item.Path + ": duplicate interaction \"" + id + "\"."
                    );
                }
                int source = rules.IndexOf(item.Str("source"));
                int target = rules.IndexOf(item.Str("target"));
                if (source < 0 || target < 0)
                {
                    throw new DataFormatException(
                        item.Path + ": source and target must be fields listed above."
                    );
                }
                interactions.Add(
                    new FieldInteraction(
                        id,
                        source,
                        target,
                        item.Int("rate", -1_000_000, 1_000_000),
                        item.Has("threshold") ? item.Int("threshold", -MaxFieldMm, MaxFieldMm) : 0
                    )
                );
            }
            return new FieldRules(
                rules.TileCells,
                rules.SleepAfterSteps,
                fields,
                interactions,
                ReadWater(root["water"]),
                ReadGround(root["ground"])
            );
        }

        private static GroundRules ReadGround(JsonValue item)
        {
            item.OnlyKeys(
                "$comment",
                "unitsPerUm",
                "infiltrationUmPerS",
                "dryingPerS",
                "mudBaseStart",
                "mudCapStart",
                "mudCapNum",
                "mudCapDen",
                "churnAtFullWetness",
                "churnWeight",
                "soils"
            );
            var weights = item["churnWeight"];
            weights.OnlyKeys("foot", "horse", "wheeled", "water");
            var churnWeight = new[]
            {
                weights.Int("foot", 0, 10_000),
                weights.Int("horse", 0, 10_000),
                weights.Int("wheeled", 0, 10_000),
                weights.Int("water", 0, 10_000),
            };
            var soils = new List<SoilRules>();
            foreach (var soil in item.Array("soils"))
            {
                soil.OnlyKeys("$comment", "id", "churnPermille", "capPermille");
                string id = DataIds.Require(soil["id"]);
                if (soils.Exists(s => string.Equals(s.Id, id, StringComparison.Ordinal)))
                {
                    throw new DataFormatException(soil.Path + ": duplicate soil \"" + id + "\".");
                }
                soils.Add(
                    new SoilRules(
                        soils.Count,
                        id,
                        soil.Int("churnPermille", 0, 10_000),
                        soil.Int("capPermille", 0, 1_000)
                    )
                );
            }
            if (soils.Count == 0 || soils.Count > 255)
            {
                throw new DataFormatException(
                    item.Path + ": 1 to 255 soils, the first being the default."
                );
            }
            int capDen = item.Int("mudCapDen", 1, 1_000);
            return new GroundRules(
                item.Int("unitsPerUm", 1, 1_000),
                item.Int("infiltrationUmPerS", 0, 1_000_000),
                item.Int("dryingPerS", 0, 65_535),
                item.Int("mudBaseStart", 0, 65_535),
                item.Int("mudCapStart", 0, 65_535),
                item.Int("mudCapNum", 0, 1_000),
                capDen,
                item.Int("churnAtFullWetness", 0, 65_535),
                churnWeight,
                soils
            );
        }

        private static WaterRules ReadWater(JsonValue item)
        {
            item.OnlyKeys(
                "$comment",
                "substepsPerFieldStep",
                "pipeGainPermille",
                "bedFrictionPpm",
                "fluxDeadbandUmPerS",
                "headDeadbandUm",
                "dryDepthUm"
            );
            return new WaterRules(
                item.Int("substepsPerFieldStep", 1, 16),
                item.Int("pipeGainPermille", 1, 10_000),
                item.Int("bedFrictionPpm", 0, 1_000_000),
                item.Int("fluxDeadbandUmPerS", 0, 1_000_000),
                item.Int("headDeadbandUm", 0, 1_000_000),
                item.Int("dryDepthUm", 0, 1_000_000)
            );
        }

        private static RouteRules ReadRoutes(JsonValue root, ref bool placeholders)
        {
            root.OnlyKeys(
                "$comment",
                "version",
                "status",
                "capPercent",
                "coarseCells",
                "clearanceCells"
            );
            if (root.Int("version") != RoutesVersion)
            {
                throw new DataFormatException(root.Path + ": version must be 0.");
            }
            placeholders |= ReadStatus(root);
            var clearance = root["clearanceCells"];
            clearance.OnlyKeys("foot", "horse", "wheeled");
            return new RouteRules(
                root.Int("capPercent", 100, 1_000),
                root.Int("coarseCells", 1, 16),
                clearance.Int("foot", 1, 8),
                clearance.Int("horse", 1, 8),
                clearance.Int("wheeled", 1, 8)
            );
        }

        private static PowerRules[] ReadPowers(
            JsonValue root,
            FieldRules fields,
            ref bool placeholders,
            out int latestCastTick
        )
        {
            root.OnlyKeys("$comment", "version", "status", "latestCastTick", "powers");
            if (root.Int("version") != PowersVersion)
            {
                throw new DataFormatException(root.Path + ": version must be 0.");
            }
            placeholders |= ReadStatus(root);
            latestCastTick = root.Int("latestCastTick", 0, MaxCastTick);
            var list = new List<PowerRules>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in root.Array("powers"))
            {
                item.OnlyKeys(
                    "$comment",
                    "id",
                    "status",
                    "area",
                    "rangeRule",
                    "windUpTicks",
                    "durationTicks",
                    "writes",
                    "rot",
                    "lightning",
                    "windShift"
                );
                string id = DataIds.Require(item["id"]);
                if (!ids.Add(id))
                {
                    throw new DataFormatException(item.Path + ": the power is listed twice.");
                }
                placeholders |= ReadStatus(item);
                var area = item["area"];
                area.OnlyKeys("$comment", "shape", "minRadiusMm", "maxRadiusMm", "defaultRadiusMm");
                if (!string.Equals(area.Str("shape"), "circle", StringComparison.Ordinal))
                {
                    throw new DataFormatException(area.Path + ": only circles in ruleset v0.");
                }
                int min = area.Int("minRadiusMm", 1_000, 1_000_000);
                int max = area.Int("maxRadiusMm", min, 1_000_000);
                int byDefault = area.Int("defaultRadiusMm", min, max);
                var range = item["rangeRule"];
                range.OnlyKeys("$comment", "minDistanceMm", "minSoldiersPerCoarseCell");
                var writes = new List<PowerWrite>();
                foreach (var write in item.Array("writes"))
                {
                    write.OnlyKeys("$comment", "field", "ratePerS");
                    string field = write.Str("field");
                    if (fields.IndexOf(field) < 0 || Array.IndexOf(PowerWritableFields, field) < 0)
                    {
                        throw new DataFormatException(
                            write.Path
                                + ": powers may write only water, and fields.json must define it (\""
                                + field
                                + "\")."
                        );
                    }
                    writes.Add(new PowerWrite(field, write.Int("ratePerS", 1, 100_000_000)));
                }
                var power = new PowerRules(
                    id,
                    list.Count,
                    min,
                    max,
                    byDefault,
                    range.Int("minDistanceMm", 0, 1_000_000),
                    range.Int("minSoldiersPerCoarseCell", 1, 1_000),
                    WholeFieldSteps(item, "windUpTicks", 0),
                    WholeFieldSteps(
                        item,
                        "durationTicks",
                        item.Has("lightning") ? 0 : FieldStepTicks
                    ),
                    writes.AsReadOnly()
                );
                if (item.Has("rot"))
                {
                    // Rot v0 (S2 12.3): its duration is the time a segment takes to fall to its new strength.
                    var rot = item["rot"];
                    rot.OnlyKeys(
                        "$comment",
                        "floorPermille",
                        "stackPermille",
                        "stackFloorPermille"
                    );
                    if (power.WindUpTicks == 0)
                    {
                        // A Rot's state counts from the tick its wind-up ends; tick 0 means "none under way".
                        throw new DataFormatException(
                            item.Path + ".windUpTicks: a Rot needs a wind-up."
                        );
                    }
                    power.Rot = new RotRules
                    {
                        RotTicks = power.DurationTicks,
                        FloorPermille = rot.Int("floorPermille", 0, 1_000),
                        StackPermille = rot.Int("stackPermille", 0, 1_000),
                        StackFloorPermille = rot.Int("stackFloorPermille", 0, 1_000),
                    };
                }
                if (item.Has("lightning"))
                {
                    var l = item["lightning"];
                    l.OnlyKeys(
                        "$comment",
                        "treeSearchMm",
                        "fallTicks",
                        "ignitionRadiusMm",
                        "ignitionMaxWetness",
                        "burnTicks"
                    );
                    if (power.WindUpTicks == 0 || min != max)
                    {
                        // The strike comes after its wind-up (0 means none yet); its area is fixed (S2 12.1).
                        throw new DataFormatException(
                            item.Path + ": Lightning needs a wind-up and one fixed radius."
                        );
                    }
                    power.Lightning = new LightningRules
                    {
                        TreeSearchMm = l.Int("treeSearchMm", 0, max),
                        FallTicks = l.Int("fallTicks", 1, 1_200),
                        IgnitionRadiusMm = l.Int("ignitionRadiusMm", 0, max),
                        IgnitionMaxWetness = l.Int("ignitionMaxWetness", 0, 65_535),
                        BurnTicks = l.Int("burnTicks", 1, 72_000),
                    };
                }
                if (item.Has("windShift"))
                {
                    var ws = item["windShift"];
                    ws.OnlyKeys("$comment", "strengthMmPerS", "plumeReachMm", "plumeHalfAngleCd");
                    if (power.WindUpTicks == 0)
                    {
                        throw new DataFormatException(
                            item.Path + ".windUpTicks: a Wind shift needs a wind-up."
                        );
                    }
                    power.WindShift = new WindShiftRules
                    {
                        StrengthMmPerS = ws.Int("strengthMmPerS", 1, 100_000),
                        PlumeReachMm = ws.Int("plumeReachMm", 0, 1_000_000),
                        PlumeHalfAngleCd = ws.Int("plumeHalfAngleCd", 0, 8_900),
                    };
                }
                int effects =
                    (power.Rot != null ? 1 : 0)
                    + (writes.Count > 0 ? 1 : 0)
                    + (power.Lightning != null ? 1 : 0)
                    + (power.WindShift != null ? 1 : 0);
                if (effects != 1)
                {
                    throw new DataFormatException(
                        item.Path
                            + ": a power writes fields, rots wood, strikes or shifts wind, one of them."
                    );
                }
                list.Add(power);
            }
            return list.ToArray();
        }

        private static TerrainRules ReadTerrain(
            JsonValue root,
            HazardRules hazards,
            StructureRules structures,
            ref bool placeholders
        )
        {
            root.OnlyKeys(
                "$comment",
                "version",
                "status",
                "bufferFromDeploymentMm",
                "pieces",
                "battleMadeBlockers"
            );
            if (root.Int("version") != TerrainVersion)
            {
                throw new DataFormatException(root.Path + ": version must be 0.");
            }
            placeholders |= ReadStatus(root);
            int buffer = root.Int("bufferFromDeploymentMm", 0, 1_000_000);
            var list = new List<PieceRules>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in root.Array("pieces"))
            {
                string id = DataIds.Require(item["id"]);
                if (!ids.Add(id))
                {
                    throw new DataFormatException(item.Path + ": the piece is listed twice.");
                }
                string kindName = item.Str("kind");
                PieceRules piece;
                switch (kindName)
                {
                    case "channel":
                        item.OnlyKeys(
                            "$comment",
                            "id",
                            "kind",
                            "minPoints",
                            "maxPoints",
                            "minLengthMm",
                            "maxLengthMm",
                            "minWidthMm",
                            "maxWidthMm",
                            "minDepthMm",
                            "maxDepthMm",
                            "sideCells",
                            "sideDepthPermille"
                        );
                        piece = Polyline(item, id, PieceKind.Channel);
                        piece.MinWidthMm = item.Int("minWidthMm", 1, 100_000);
                        piece.MaxWidthMm = item.Int("maxWidthMm", piece.MinWidthMm, 100_000);
                        // Never a cliff: a lethal drop needs the ruleset's lethal height.
                        piece.MinDepthMm = item.Int("minDepthMm", 1, hazards.LethalDropMm - 1);
                        piece.MaxDepthMm = item.Int(
                            "maxDepthMm",
                            piece.MinDepthMm,
                            hazards.LethalDropMm - 1
                        );
                        piece.SideCells = item.Int("sideCells", 0, 16);
                        piece.SideDepthPermille = item.Int("sideDepthPermille", 0, 1_000);
                        break;
                    case "ridge":
                    case "hollow":
                        bool ridge = kindName == "ridge";
                        string size = ridge ? "Height" : "Depth";
                        item.OnlyKeys(
                            "$comment",
                            "id",
                            "kind",
                            "minPoints",
                            "maxPoints",
                            "minLengthMm",
                            "maxLengthMm",
                            "min" + size + "Mm",
                            "max" + size + "Mm",
                            "topWidthMm",
                            "sideSlopePermille"
                        );
                        piece = Polyline(item, id, ridge ? PieceKind.Ridge : PieceKind.Hollow);
                        // Never a cliff: a lethal drop needs the ruleset's lethal height.
                        int min = item.Int("min" + size + "Mm", 1, hazards.LethalDropMm - 1);
                        int max = item.Int("max" + size + "Mm", min, hazards.LethalDropMm - 1);
                        if (ridge)
                        {
                            piece.MinHeightMm = min;
                            piece.MaxHeightMm = max;
                        }
                        else
                        {
                            piece.MinDepthMm = min;
                            piece.MaxDepthMm = max;
                        }
                        piece.TopWidthMm = item.Int("topWidthMm", 0, 100_000);
                        piece.SideSlopePermille = item.Int("sideSlopePermille", 1, 100_000);
                        break;
                    case "spring":
                        item.OnlyKeys(
                            "$comment",
                            "id",
                            "kind",
                            "sourceBlockCells",
                            "minDischargeLPerS",
                            "maxDischargeLPerS",
                            "defaultDischargeLPerS"
                        );
                        piece = new PieceRules(id, PieceKind.Spring);
                        piece.SourceBlockCells = item.Int("sourceBlockCells", 1, 64);
                        piece.MinDischargeLPerS = item.Int("minDischargeLPerS", 1, 1_000_000);
                        piece.MaxDischargeLPerS = item.Int(
                            "maxDischargeLPerS",
                            piece.MinDischargeLPerS,
                            1_000_000
                        );
                        piece.DefaultDischargeLPerS = item.Int(
                            "defaultDischargeLPerS",
                            piece.MinDischargeLPerS,
                            piece.MaxDischargeLPerS
                        );
                        break;
                    case "boulder":
                        item.OnlyKeys("$comment", "id", "kind", "sizeMm", "boulderHeightMm");
                        piece = new PieceRules(id, PieceKind.Boulder);
                        piece.SizeMm = item.Int("sizeMm", 1, 100_000);
                        piece.BoulderHeightMm = item.Int(
                            "boulderHeightMm",
                            1,
                            hazards.LethalDropMm - 1
                        );
                        break;
                    case "bridge":
                        item.OnlyKeys(
                            "$comment",
                            "id",
                            "kind",
                            "structure",
                            "minSpanMm",
                            "maxSpanMm",
                            "bankMinAboveWaterMm",
                            "footprintEndCells"
                        );
                        piece = new PieceRules(id, PieceKind.Bridge);
                        string structure = item.Str("structure");
                        piece.Structure =
                            structures.Kind(structure)
                            ?? throw new DataFormatException(
                                item.Path
                                    + ".structure: no kind \""
                                    + structure
                                    + "\" in load.json."
                            );
                        if (piece.Structure.IsIce || piece.Structure.SegmentCellsAlong < 1)
                        {
                            throw new DataFormatException(
                                item.Path + ".structure: a bridge kind with segments."
                            );
                        }
                        piece.MinSpanMm = item.Int("minSpanMm", 1_000, 1_000_000);
                        piece.MaxSpanMm = item.Int("maxSpanMm", piece.MinSpanMm, 1_000_000);
                        piece.BankMinAboveWaterMm = item.Int("bankMinAboveWaterMm", 0, 100_000);
                        piece.FootprintEndCells = item.Int("footprintEndCells", 0, 8);
                        break;
                    case "line-blocker":
                        item.OnlyKeys(
                            "$comment",
                            "id",
                            "kind",
                            "material",
                            "minPoints",
                            "maxPoints",
                            "minLengthMm",
                            "maxLengthMm",
                            "heightMm",
                            "crossingPermille"
                        );
                        piece = Polyline(item, id, PieceKind.Line);
                        piece.Material = DataIds.Require(item["material"]);
                        piece.LineHeightMm = item.Int("heightMm", 0, 100_000);
                        var crossing = item["crossingPermille"];
                        crossing.OnlyKeys("foot", "horse", "wheeled");
                        piece.CrossingPermille = new[]
                        {
                            crossing.Int("foot", 0, 1_000),
                            crossing.Int("horse", 0, 1_000),
                            crossing.Int("wheeled", 0, 1_000),
                        };
                        break;
                    case "trees":
                        bool grove = string.Equals(
                            item.Str("shape"),
                            "circle",
                            StringComparison.Ordinal
                        );
                        if (grove)
                        {
                            item.OnlyKeys(
                                "$comment",
                                "id",
                                "kind",
                                "shape",
                                "minRadiusMm",
                                "maxRadiusMm",
                                "treeEveryCells",
                                "treeMinHeightMm",
                                "treeMaxHeightMm",
                                "trunkPermille",
                                "woodlandPermille"
                            );
                            piece = new PieceRules(id, PieceKind.Trees) { IsCircle = true };
                            piece.MinRadiusMm = item.Int("minRadiusMm", 1_000, 1_000_000);
                            piece.MaxRadiusMm = item.Int(
                                "maxRadiusMm",
                                piece.MinRadiusMm,
                                1_000_000
                            );
                            piece.TreeEveryCells = item.Int("treeEveryCells", 1, 64);
                            piece.WoodlandPermille = ClassPermille(item["woodlandPermille"]);
                        }
                        else if (
                            string.Equals(item.Str("shape"), "polyline", StringComparison.Ordinal)
                        )
                        {
                            item.OnlyKeys(
                                "$comment",
                                "id",
                                "kind",
                                "shape",
                                "minPoints",
                                "maxPoints",
                                "minLengthMm",
                                "maxLengthMm",
                                "treeSpacingMm",
                                "treeMinHeightMm",
                                "treeMaxHeightMm",
                                "trunkPermille"
                            );
                            piece = Polyline(item, id, PieceKind.Trees);
                            piece.TreeSpacingMm = item.Int("treeSpacingMm", 1_000, 1_000_000);
                        }
                        else
                        {
                            throw new DataFormatException(
                                item.Path + ".shape: circle or polyline."
                            );
                        }
                        piece.TreeMinHeightMm = item.Int("treeMinHeightMm", 1_000, 100_000);
                        piece.TreeMaxHeightMm = item.Int(
                            "treeMaxHeightMm",
                            piece.TreeMinHeightMm,
                            100_000
                        );
                        piece.TrunkPermille = ClassPermille(item["trunkPermille"]);
                        break;
                    case "herd":
                        item.OnlyKeys(
                            "$comment",
                            "id",
                            "kind",
                            "minRadiusMm",
                            "maxRadiusMm",
                            "minAnimals",
                            "maxAnimals",
                            "defaultAnimals"
                        );
                        piece = new PieceRules(id, PieceKind.Herd) { IsCircle = true };
                        piece.MinRadiusMm = item.Int("minRadiusMm", 1_000, 1_000_000);
                        piece.MaxRadiusMm = item.Int("maxRadiusMm", piece.MinRadiusMm, 1_000_000);
                        piece.MinAnimals = item.Int("minAnimals", 1, 10_000);
                        piece.MaxAnimals = item.Int("maxAnimals", piece.MinAnimals, 10_000);
                        piece.DefaultAnimals = item.Int(
                            "defaultAnimals",
                            piece.MinAnimals,
                            piece.MaxAnimals
                        );
                        break;
                    default:
                        throw new DataFormatException(
                            item.Path
                                + ".kind: channel, ridge, hollow, spring, boulder, line-blocker, bridge, trees or herd."
                        );
                }
                list.Add(piece);
            }
            var terrain = new TerrainRules(buffer, list.AsReadOnly());
            if (root.Has("battleMadeBlockers"))
            {
                var blockers = root["battleMadeBlockers"];
                blockers.OnlyKeys("$comment", "wreck", "felledTree", "fire");
                if (blockers.Has("wreck"))
                {
                    terrain.Wreck = ReadBlocker(blockers["wreck"]);
                }
                if (blockers.Has("felledTree"))
                {
                    terrain.FelledTree = ReadBlocker(blockers["felledTree"]);
                }
                if (blockers.Has("fire"))
                {
                    terrain.Fire = ReadBlocker(blockers["fire"]);
                }
            }
            return terrain;
        }

        /// <summary>A battle-made blocker's stamp (spec S2 13.2): per-class crossing speeds and clearing times.</summary>
        private static BlockerRules ReadBlocker(JsonValue item)
        {
            item.OnlyKeys(
                "$comment",
                "crossingPermille",
                "crownPermille",
                "crownLengthMm",
                "crownWidthCells",
                "crushEdgeMm",
                "engineerClearTicks",
                "footRegimentClearTicks"
            );
            var blocker = new BlockerRules(
                ClassPermille(item["crossingPermille"]),
                item.Int("engineerClearTicks", 1, 72_000),
                item.Int("footRegimentClearTicks", 1, 72_000)
            );
            if (item.Has("crownPermille"))
            {
                blocker.CrownPermille = ClassPermille(item["crownPermille"]);
                blocker.CrownLengthMm = item.Int("crownLengthMm", 0, 100_000);
                blocker.CrownWidthCells = item.Int("crownWidthCells", 1, 15);
            }
            if (item.Has("crushEdgeMm"))
            {
                blocker.CrushEdgeMm = item.Int("crushEdgeMm", 0, 100_000);
            }
            return blocker;
        }

        private static int[] ClassPermille(JsonValue crossing)
        {
            crossing.OnlyKeys("foot", "horse", "wheeled");
            return new[]
            {
                crossing.Int("foot", 0, 1_000),
                crossing.Int("horse", 0, 1_000),
                crossing.Int("wheeled", 0, 1_000),
            };
        }

        private static PieceRules Polyline(JsonValue item, string id, PieceKind kind)
        {
            var piece = new PieceRules(id, kind);
            piece.MinPoints = item.Int("minPoints", 2, 64);
            piece.MaxPoints = item.Int("maxPoints", piece.MinPoints, 64);
            piece.MinLengthMm = item.Int("minLengthMm", 1, 1_000_000);
            piece.MaxLengthMm = item.Int("maxLengthMm", piece.MinLengthMm, 1_000_000);
            return piece;
        }

        /// <summary>A timing in whole field steps, so the number of writes never depends on the cast tick's phase.</summary>
        private static int WholeFieldSteps(JsonValue item, string key, int min)
        {
            int ticks = item.Int(key, min, MaxCastTick);
            if (ticks % FieldStepTicks != 0)
            {
                throw new DataFormatException(
                    item.Path
                        + "."
                        + key
                        + ": a multiple of "
                        + FieldStepTicks
                        + " ticks (one field step)."
                );
            }
            return ticks;
        }

        private static HazardRules ReadHazards(JsonValue root, ref bool placeholders)
        {
            root.OnlyKeys(
                "$comment",
                "version",
                "status",
                "lethalDropMm",
                "teeterTicks",
                "teeterPressureMm",
                "bankExitStunTicks"
            );
            if (root.Int("version") != HazardsVersion)
            {
                throw new DataFormatException(root.Path + ": version must be 0.");
            }
            placeholders |= ReadStatus(root);
            return new HazardRules(
                root.Int("lethalDropMm", 100, 1_000_000),
                root.Int("teeterTicks", 1, 1_200),
                root.Int("teeterPressureMm", 1, 10_000),
                root.Int("bankExitStunTicks", 0, 1_200)
            );
        }

        private static FormationRules ReadFormation(JsonValue item)
        {
            item.OnlyKeys("files", "fileSpacingMm", "rankSpacingMm", "minSoldiers", "maxSoldiers");
            int min = item.Int("minSoldiers", 1, MaxRegimentSoldiers);
            int max = item.Int("maxSoldiers", 1, MaxRegimentSoldiers);
            if (max < min)
            {
                throw new DataFormatException(item.Path + ": maxSoldiers is below minSoldiers.");
            }
            int files = item.Int("files", 1, 1_000);
            int fileSpacing = item.Int("fileSpacingMm", MinRadiusMm, 20_000);
            int rankSpacing = item.Int("rankSpacingMm", MinRadiusMm, 20_000);
            // The largest regiment's block must fit in a kilometre each way: movement squares distances across it.
            long depth = (long)((max - 1 + files - 1) / files) * rankSpacing;
            if ((long)files * fileSpacing > MaxFormationMm || depth > MaxFormationMm)
            {
                throw new DataFormatException(
                    item.Path + ": the largest regiment's formation is wider or deeper than 1 km."
                );
            }
            return new FormationRules(files, fileSpacing, rankSpacing, min, max);
        }

        private static bool ReadStatus(JsonValue root)
        {
            if (!root.Has("status"))
            {
                return false;
            }
            string status = root.Str("status");
            if (status == "placeholder")
            {
                return true;
            }
            if (status == "settled")
            {
                return false;
            }
            throw new DataFormatException(
                root.Path + ": status must be \"placeholder\" or \"settled\"."
            );
        }

        private static MovementClass ParseMovementClass(JsonValue value)
        {
            switch (value.AsString)
            {
                case "foot":
                    return MovementClass.Foot;
                case "horse":
                    return MovementClass.Horse;
                case "wheeled":
                    return MovementClass.Wheeled;
                case "water":
                    return MovementClass.Water;
                default:
                    throw new DataFormatException(
                        value.Path + ": unknown movement class \"" + value.AsString + "\"."
                    );
            }
        }
    }
}
