using System;
using GodGame.Sim.Math;
using GodGame.Sim.Rules;

namespace GodGame.Sim
{
    /// <summary>Volley range with wind along the shot and height (spec S2, section 6.3).</summary>
    public static class Volleys
    {
        /// <summary>
        /// Calm range × the clamped wind factor, plus the capped height gain, in mm. Along-shot wind is the map's
        /// prevailing wind projected on the shot (positive = tailwind; the Wind shift plume joins with M5 item 7); a
        /// regiment's height is its centroid's ground (S2 says the officer's cell: the centroid keeps a regiment
        /// whose officer fell readable).
        /// </summary>
        public static long RangeMm(
            ProjectileRules p,
            MapData map,
            Terrain terrain,
            FixVec2 from,
            FixVec2 to
        ) => RangeMm(p, map, terrain, from, to, null, null, 0);

        public static long RangeMm(
            ProjectileRules p,
            MapData map,
            Terrain terrain,
            FixVec2 from,
            FixVec2 to,
            BattlePlan? plan,
            CastStates? casts,
            int tick
        )
        {
            long fromX = RegimentSummary.Mm(from.X.Raw);
            long fromY = RegimentSummary.Mm(from.Y.Raw);
            long toX = RegimentSummary.Mm(to.X.Raw);
            long toY = RegimentSummary.Mm(to.Y.Raw);
            long dx = toX - fromX;
            long dy = toY - fromY;
            long length = RegimentSummary.Length(dx, dy);
            long windX = map.WindXMmPerS;
            long windY = map.WindYMmPerS;
            if (WindPlumes.AnyActive(plan, casts, tick))
            {
                WindPlumes.WindAt(map, plan, casts, tick, fromX, fromY, out long wx0, out long wy0);
                WindPlumes.WindAt(
                    map,
                    plan,
                    casts,
                    tick,
                    (fromX + toX) / 2,
                    (fromY + toY) / 2,
                    out long wx1,
                    out long wy1
                );
                WindPlumes.WindAt(map, plan, casts, tick, toX, toY, out long wx2, out long wy2);
                windX = (wx0 + wx1 + wx2) / 3;
                windY = (wy0 + wy1 + wy2) / 3;
            }
            long along = length == 0 ? 0 : (windX * dx + windY * dy) / length;
            long factor = 1000 + along * p.WindPermillePerMPerS / 1000;
            factor = System.Math.Max(
                p.WindClampMinPermille,
                System.Math.Min(p.WindClampMaxPermille, factor)
            );
            long height =
                (long)p.HeightGainPerMm * (terrain.HeightMmAt(from) - terrain.HeightMmAt(to));
            height = System.Math.Max(
                -p.HeightGainCapMm,
                System.Math.Min(p.HeightGainCapMm, height)
            );
            return System.Math.Max(0, p.RangeMm * factor / 1000 + height);
        }
    }

    /// <summary>
    /// The combat step (spec S2, sections 5 and 6). Melee per soldier through the spatial hash: a soldier on its feet
    /// swings at the nearest enemy within body contact plus its reach (ties: the lower slot), once per swing interval
    /// at a seeded phase, and hits on the seeded stream (combat, soldier, tick). Volleys per regiment, never per arrow:
    /// a ranged regiment with a Shoot order, ammunition and a loaded volley shoots with every archer on its feet and
    /// not in melee; the hits land after the flight time on soldiers of the target within the impact radius of the
    /// aim point, picked on the seeded stream, and hits with nobody there miss.
    /// <para>
    /// Determinism: the swing pass runs in parallel and writes only its own soldier's strike; damage is applied
    /// serially in striker slot order, then volleys land in shooter slot order, then the dead are despawned in slot
    /// order, each with the regiment whose blow killed it (the first to take its health to 0) as the cause's source.
    /// </para>
    /// </summary>
    public sealed class CombatSystem : ISimSystem
    {
        public const int SwingSystemId = 7_001;
        public const int VolleySystemId = 7_002;
        public const int VolleyLandSystemId = 7_003;
        public const int StoneLandSystemId = 7_004;

        /// <summary>A stone's launch key: regiment slot × this + the stone's number in the regiment's ammunition.</summary>
        public const int StoneKeyStride = 512;
        public const int ChunkSize = 512;

        /// <summary>The swing search keeps at most this many neighbours (a fixed buffer; contact range is a metre or two).</summary>
        public const int MaxNeighbours = 256;

        private readonly Ruleset _rules;
        private readonly MapData _map;
        private readonly Terrain _terrain;
        private readonly Navigation? _navigation;
        private readonly BattlePlan? _plan;
        private readonly EngineCrews _crews;
        private int[] _crushedBy = new int[0];
        private readonly RegimentSummary _summary = new RegimentSummary();
        private readonly long[] _typeRadiusRaw;
        private readonly long[] _typeReachRaw;
        private readonly int[] _typeDamage;
        private readonly int[] _typeHit;
        private readonly int[] _typeInterval;
        private readonly long _maxRadiusRaw;
        private readonly long _maxReachRaw;

        // Scratch, overwritten every run before it is read.
        private SpatialHash? _hash;
        private int[] _strikeTarget = new int[0];
        private int[] _strikeDamage = new int[0];
        private bool[] _engaged = new bool[0];
        private int[] _killer = new int[0];
        private int[] _shooters = new int[0];
        private int[] _candidates = new int[0];
        private bool[] _near = new bool[0];

        /// <summary>
        /// Regiments whose outline is further than this from every enemy can't have a soldier in reach (two of the
        /// largest bodies plus the longest reach, with a metre to spare), so their soldiers skip the swing search.
        /// </summary>
        private readonly long _contactMm;

        public CombatSystem(Ruleset rules, MapData map, Terrain terrain)
            : this(rules, map, terrain, null, null) { }

        /// <summary>With navigation, a smashed engine leaves a wreck stamped on the ground (spec S2 2.1, 13.2).</summary>
        public CombatSystem(Ruleset rules, Navigation navigation, BattlePlan? plan = null)
            : this(
                rules,
                (navigation ?? throw new ArgumentNullException(nameof(navigation))).Map,
                navigation.Terrain,
                navigation,
                plan
            ) { }

        private CombatSystem(
            Ruleset rules,
            MapData map,
            Terrain terrain,
            Navigation? navigation,
            BattlePlan? plan
        )
        {
            _rules = rules ?? throw new ArgumentNullException(nameof(rules));
            _map = map ?? throw new ArgumentNullException(nameof(map));
            _terrain = terrain ?? throw new ArgumentNullException(nameof(terrain));
            _navigation = navigation;
            _plan = plan;
            _crews = new EngineCrews(rules);
            var types = rules.UnitTypes;
            _typeRadiusRaw = new long[types.Count];
            _typeReachRaw = new long[types.Count];
            _typeDamage = new int[types.Count];
            _typeHit = new int[types.Count];
            _typeInterval = new int[types.Count];
            for (int t = 0; t < types.Count; t++)
            {
                _typeRadiusRaw[t] = Fix.FromRatio(types[t].RadiusMm, 1000).Raw;
                _maxRadiusRaw = System.Math.Max(_maxRadiusRaw, _typeRadiusRaw[t]);
                var melee = types[t].Melee;
                if (melee == null)
                {
                    _typeReachRaw[t] = -1; // doesn't swing
                    continue;
                }
                _typeReachRaw[t] = Fix.FromRatio(melee.ReachMm, 1000).Raw;
                _typeDamage[t] = melee.Damage;
                _typeHit[t] = melee.HitPermille;
                _typeInterval[t] = melee.IntervalTicks;
                _maxReachRaw = System.Math.Max(_maxReachRaw, _typeReachRaw[t]);
            }
            _contactMm = RegimentSummary.Mm(2 * _maxRadiusRaw + _maxReachRaw) + 1_000;
        }

        public TickStep Step => TickStep.Combat;

        public TickRate Rate => TickRate.EveryTick;

        public void Run(TickContext context)
        {
            var world = context.World;
            int capacity = world.Units.Capacity;
            if (_strikeTarget.Length < capacity)
            {
                _strikeTarget = new int[capacity];
                _strikeDamage = new int[capacity];
                _engaged = new bool[capacity];
                _killer = new int[capacity];
                _crushedBy = new int[capacity];
                _candidates = new int[capacity];
            }
            if (_hash == null)
            {
                _hash = new SpatialHash(
                    _map.Width,
                    _map.Depth,
                    MovementSystem.HashCellSize,
                    capacity
                );
            }
            if (_near.Length != world.Regiments.Capacity)
            {
                _near = new bool[world.Regiments.Capacity];
            }
            int highWater = world.Units.HighWater;
            _summary.Gather(world);
            bool contact = _summary.NearEnemy(world, _contactMm, _near);
            bool volleys = AnyVolley(world, context.Tick);
            if (!contact && !volleys)
            {
                return; // nobody in reach and no volley to land or shoot: nothing can be hurt this tick
            }
            _hash.Build(world);
            if (contact)
            {
                context.Runner.For(
                    highWater,
                    ChunkSize,
                    new SwingKernel(this, world, _hash, context.Seed, context.Tick)
                );
            }
            else
            {
                // No melee anywhere: no strikes, and every archer is free to shoot.
                for (int u = 0; u < highWater; u++)
                {
                    _strikeTarget[u] = -1;
                    _engaged[u] = false;
                }
            }

            for (int u = 0; u < highWater; u++)
            {
                _killer[u] = -1;
                _crushedBy[u] = CauseLog.None;
            }
            for (int u = 0; u < highWater; u++)
            {
                int victim = _strikeTarget[u];
                if (victim >= 0 && world.Units.IsAlive(u))
                {
                    Hurt(world, victim, _strikeDamage[u], world.UnitRegiment[u]);
                }
            }
            Volley(world, context);
            var log = world.Causes;
            for (int u = 0; u < highWater; u++)
            {
                if (_killer[u] < 0 || !world.Units.IsAlive(u))
                {
                    continue;
                }
                int r = world.UnitRegiment[u];
                if (EngineCrews.IsEngine(world, _rules, u))
                {
                    Wreck(world, context, u, CauseKind.EngineWrecked);
                    continue;
                }
                if (_crushedBy[u] != CauseLog.None)
                {
                    log?.Add(CauseKind.SoldierCrushed, context.Tick, r, u, _crushedBy[u]);
                }
                else
                {
                    log?.Add(CauseKind.SoldierKilled, context.Tick, r, _killer[u], CauseLog.None);
                }
                world.DespawnUnit(world.Units.IdOf(u));
                world.Counters.Killed++;
            }
        }

        /// <summary>
        /// An engine becomes a wreck (spec S2 2.1, 13.2): logged, despawned, and its body's cells stamped as a battle-made
        /// blocker (when this step has navigation). Serial; callers go in unit slot order.
        /// </summary>
        public static void Wreck(
            World world,
            Navigation? navigation,
            TickContext context,
            int u,
            CauseKind kind
        )
        {
            int r = world.UnitRegiment[u];
            var position = world.Position[u];
            int radiusMm = navigation?.Rules.UnitTypes[world.UnitType[u]].RadiusMm ?? 0;
            // Detail: the wreck's blocker index, the one the blocker list hands out next.
            int logged =
                world.Causes?.Add(kind, context.Tick, r, world.Blockers.Count, CauseLog.None)
                ?? CauseLog.None;
            world.DespawnUnit(world.Units.IdOf(u));
            world.Counters.Killed++;
            if (navigation == null || navigation.Rules.Terrain.Wreck == null)
            {
                return;
            }
            var cells = EngineCrews.WreckCells(navigation.Terrain, position, radiusMm);
            navigation.AddBlocker(
                context,
                BlockerKind.Wreck,
                cells,
                new byte[cells.Length],
                logged
            );
        }

        private void Wreck(World world, TickContext context, int u, CauseKind kind) =>
            Wreck(world, _navigation, context, u, kind);

        /// <summary>Whether a volley lands this tick or a regiment is ready to shoot.</summary>
        private bool AnyVolley(World world, int tick)
        {
            var army = world.Army;
            for (int r = 0; r < world.Regiments.HighWater; r++)
            {
                if (
                    world.Regiments.IsAlive(r)
                    && ((army.VolleyLands[r] == tick && tick != 0) || Ready(world, r, tick))
                )
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Takes health off a soldier; the regiment whose blow takes it to 0 is its killer.</summary>
        private void Hurt(World world, int victim, int damage, int byRegiment)
        {
            if (damage <= 0 || world.Health[victim] <= 0)
            {
                return;
            }
            world.Health[victim] -= damage;
            if (world.Health[victim] <= 0)
            {
                _killer[victim] = byRegiment;
            }
        }

        /// <summary>Volleys land (shooter slot order), then loaded regiments shoot (slot order).</summary>
        private void Volley(World world, TickContext context)
        {
            var army = world.Army;
            int tick = context.Tick;
            bool landing = false;
            bool shooting = false;
            for (int r = 0; r < world.Regiments.HighWater; r++)
            {
                if (!world.Regiments.IsAlive(r))
                {
                    continue;
                }
                landing |= army.VolleyLands[r] == tick && army.VolleyLands[r] != 0;
                shooting |= Ready(world, r, tick);
            }
            if (!landing && !shooting)
            {
                return;
            }
            _summary.Gather(world);
            for (int r = 0; r < world.Regiments.HighWater; r++)
            {
                if (
                    world.Regiments.IsAlive(r)
                    && army.VolleyLands[r] == tick
                    && army.VolleyLands[r] != 0
                )
                {
                    Land(world, r, context);
                }
            }
            if (!shooting)
            {
                return;
            }
            if (_shooters.Length < world.Regiments.Capacity)
            {
                _shooters = new int[world.Regiments.Capacity];
            }
            Array.Clear(_shooters, 0, _shooters.Length);
            bool stones = false;
            for (int u = 0; u < world.Units.HighWater; u++)
            {
                if (!world.Units.IsAlive(u))
                {
                    continue;
                }
                var shooterType = _rules.UnitTypes[world.RegimentUnitType[world.UnitRegiment[u]]];
                if (shooterType.Projectile != null && shooterType.Projectile.IsStone)
                {
                    stones = true; // engines throw, not soldiers: counted below
                    continue;
                }
                if (!_engaged[u] && OnFeet(world.Flags[u]) && world.Health[u] > 0)
                {
                    _shooters[world.UnitRegiment[u]]++;
                }
            }
            if (stones)
            {
                // A siege engine throws with enough crew beside it (S2 6.4).
                _crews.Gather(world);
                for (int u = 0; u < world.Units.HighWater; u++)
                {
                    if (!world.Units.IsAlive(u) || !EngineCrews.IsEngine(world, _rules, u))
                    {
                        continue;
                    }
                    var engine = _rules.UnitTypes[world.UnitType[u]].Engine!;
                    var projectile = _rules.UnitTypes[world.UnitType[u]].Projectile;
                    if (
                        projectile != null
                        && projectile.IsStone
                        && engine.CrewToFire > 0
                        && _crews.CrewNear(u) >= engine.CrewToFire
                        && OnFeet(world.Flags[u])
                    )
                    {
                        _shooters[world.UnitRegiment[u]]++;
                    }
                }
            }
            for (int r = 0; r < world.Regiments.HighWater; r++)
            {
                if (Ready(world, r, tick))
                {
                    Shoot(world, r, context);
                }
            }
        }

        private bool Ready(World world, int r, int tick)
        {
            var army = world.Army;
            if (
                army.Order[r] != RegimentOrder.Shoot
                || army.Ammo[r] <= 0
                || army.VolleyLands[r] != 0
            )
            {
                return false;
            }
            int target = army.Target[r];
            return tick >= army.ReloadReady[r]
                && target >= 0
                && world.Regiments.IsAlive(target)
                && world.RegimentAlive[target] > 0
                && _rules.UnitTypes[world.RegimentUnitType[r]].Projectile != null;
        }

        private void Shoot(World world, int r, TickContext context)
        {
            var army = world.Army;
            var p = _rules.UnitTypes[world.RegimentUnitType[r]].Projectile!;
            int target = army.Target[r];
            int shooters = _shooters[r];
            if (shooters == 0 || _summary.Count[target] == 0)
            {
                return;
            }
            var from = _summary.Centroid[r];
            long range = Volleys.RangeMm(
                p,
                _map,
                _terrain,
                from,
                _summary.Centroid[target],
                _plan,
                world.Casts,
                context.Tick
            );
            long gap = _summary.GapFrom(from, target);
            if (range == 0 || gap > range || gap < p.MinRangeMm)
            {
                return; // out of reach this moment: wait for the next tick rather than waste the volley
            }
            // Flight time scales with the distance to the target's centre; the aim leads it by its velocity.
            long toCentre = RegimentSummary.Mm((_summary.Centroid[target] - from).Length.Raw);
            // Clamped, so a long height-boosted shot can't push the landing tick past int.
            int flight = (int)
                System.Math.Max(
                    1,
                    System.Math.Min(
                        4L * p.FlightTicksAtRange,
                        (long)p.FlightTicksAtRange * toCentre / p.RangeMm
                    )
                );
            var aim = _summary.Centroid[target] + _summary.MeanVelocity[target] * flight;
            // Hit chance: near up to the close share of range, then linear down to far at full range.
            long near = range * _rules.Combat.CloseRangePermille / 1000;
            long chance =
                gap <= near || range <= near
                    ? p.HitNearPermille
                    : p.HitNearPermille
                        - (p.HitNearPermille - p.HitFarPermille) * (gap - near) / (range - near);
            // × the target's order factor (S2 2.2): close order 1,000‰, open order fewer bodies under each arrow.
            long product =
                shooters
                * chance
                * (army.Open[target] ? _rules.Combat.OpenArrowHitsPermille : 1000)
                / 1000;
            int hits = (int)(product / 1000);
            var rng = SimRandom.Stream(context.Seed, VolleySystemId, r, context.Tick);
            if (rng.NextUInt(1000) < (uint)(product % 1000))
            {
                hits++;
            }
            int scatter = 0;
            if (p.IsStone)
            {
                // A salvo: one stone per crewed engine (S2 6.4), each scattered by the range at landing.
                hits = System.Math.Min(shooters, army.Ammo[r]);
                long span = System.Math.Max(1, range - p.MinRangeMm);
                long beyond = System.Math.Max(0, System.Math.Min(span, gap - p.MinRangeMm));
                scatter = (int)(
                    p.ScatterNearMm + (p.ScatterFarMm - p.ScatterNearMm) * beyond / span
                );
                army.Ammo[r] -= hits - 1; // the line below takes the last
            }
            army.VolleyScatter[r] = scatter;
            army.Ammo[r]--;
            army.ReloadReady[r] = context.Tick + p.ReloadTicks;
            army.VolleyLands[r] = context.Tick + flight;
            army.VolleyTarget[r] = target;
            army.VolleyAim[r] = aim;
            army.VolleyHits[r] = hits;
        }

        private void Land(World world, int r, TickContext context)
        {
            var army = world.Army;
            int target = army.VolleyTarget[r];
            int hits = army.VolleyHits[r];
            var aim = army.VolleyAim[r];
            int scatter = army.VolleyScatter[r];
            army.VolleyLands[r] = 0;
            army.VolleyTarget[r] = -1;
            army.VolleyAim[r] = FixVec2.Zero;
            army.VolleyHits[r] = 0;
            army.VolleyScatter[r] = 0;
            var p = _rules.UnitTypes[world.RegimentUnitType[r]].Projectile;
            if (p == null || target < 0 || hits == 0)
            {
                return;
            }
            if (p.IsStone)
            {
                LandStones(world, r, p, aim, hits, scatter, context);
                return;
            }
            int found = _hash!.QueryRadius(
                world,
                aim,
                Fix.FromRatio(_rules.Combat.ImpactRadiusMm, 1000),
                _candidates
            );
            int count = 0;
            for (int k = 0; k < System.Math.Min(found, _candidates.Length); k++)
            {
                int u = _candidates[k];
                if (
                    world.UnitRegiment[u] == target
                    && world.Health[u] > 0
                    && (world.Flags[u] & UnitFlags.Launched) == 0
                )
                {
                    _candidates[count++] = u;
                }
            }
            if (count == 0)
            {
                return; // nobody there: the volley misses
            }
            var rng = SimRandom.Stream(context.Seed, VolleyLandSystemId, r, context.Tick);
            for (int h = 0; h < hits; h++)
            {
                int u = _candidates[rng.NextUInt((uint)count)];
                var taken = _rules.UnitTypes[world.UnitType[u]].ArrowTakenPermille;
                Hurt(world, u, (int)((long)p.Damage * taken / 1000), r);
            }
        }

        /// <summary>
        /// A siege salvo comes down (spec S2 6.4): each stone at the aim point plus a seeded scatter, in stone order. Soldiers
        /// of either side within the crush radius die (combat; crushed), those out to the launch radius are launched away
        /// from it (the siege-stone source, keyed by the regiment and the stone's number); engines and the airborne stand.
        /// </summary>
        private void LandStones(
            World world,
            int r,
            ProjectileRules p,
            FixVec2 aim,
            int stones,
            int scatterMm,
            TickContext context
        )
        {
            var type = _rules.UnitTypes[world.RegimentUnitType[r]];
            int engines = type.EnginesIn(world.RegimentStartingSize[r]);
            int first = System.Math.Max(0, p.Ammo * engines - world.Army.Ammo[r] - stones);
            var source = _rules.Launches.Source("siege-stone");
            var rng = SimRandom.Stream(context.Seed, StoneLandSystemId, r, context.Tick);
            Fix maxX = _map.Width - Fix.FromRaw(1);
            Fix maxY = _map.Depth - Fix.FromRaw(1);
            long crush = Fix.FromRatio(p.CrushRadiusMm, 1000).Raw;
            long reach = Fix.FromRatio(p.LaunchRadiusMm, 1000).Raw;
            var log = world.Causes;
            for (int k = 0; k < stones; k++)
            {
                var angle = Angle.FromUnits((int)rng.NextUInt(Angle.UnitsPerTurn));
                int off = (int)rng.NextUInt((uint)scatterMm + 1);
                var at = aim + FixVec2.FromAngle(angle, Fix.FromRatio(off, 1000));
                at = new FixVec2(Fix.Clamp(at.X, Fix.Zero, maxX), Fix.Clamp(at.Y, Fix.Zero, maxY));
                _terrain.CellOf(at, out int cx, out int cy);
                int landed =
                    log?.Add(
                        CauseKind.StoneLanded,
                        context.Tick,
                        r,
                        _terrain.Index(cx, cy),
                        CauseLog.None
                    )
                    ?? CauseLog.None;
                int found = _hash!.QueryRadius(world, at, Fix.FromRaw(reach), _candidates);
                int count = System.Math.Min(found, _candidates.Length);
                for (int i = 0; i < count; i++)
                {
                    int u = _candidates[i];
                    if (
                        !world.Units.IsAlive(u)
                        || world.Health[u] <= 0
                        || (world.Flags[u] & UnitFlags.Launched) != 0
                        || EngineCrews.IsEngine(world, _rules, u)
                    )
                    {
                        continue;
                    }
                    long dx = world.Position[u].X.Raw - at.X.Raw;
                    long dy = world.Position[u].Y.Raw - at.Y.Raw;
                    long dSq = dx * dx + dy * dy; // within the query radius: far inside a long
                    if (dSq <= crush * crush)
                    {
                        world.Health[u] = 0;
                        _killer[u] = r;
                        _crushedBy[u] = landed;
                        continue;
                    }
                    if (dSq > reach * reach || source == null)
                    {
                        continue;
                    }
                    var away = world.Position[u] - at;
                    _terrain.CellOf(world.Position[u], out int ux, out int uy);
                    Ballistics.Launch(
                        world,
                        _rules.Launches,
                        u,
                        source,
                        r * StoneKeyStride + (first + k) % StoneKeyStride,
                        away.Direction,
                        landed,
                        context.Tick,
                        context.Seed,
                        Ballistics.SurfaceMm(_terrain, world, ux, uy)
                    );
                }
            }
        }

        /// <summary>On its feet: not swept, stunned, launched or teetering, and not running away.</summary>
        private static bool OnFeet(UnitFlags flags) =>
            (
                flags
                & (
                    UnitFlags.Swept
                    | UnitFlags.Stunned
                    | UnitFlags.Launched
                    | UnitFlags.Teetering
                    | UnitFlags.Routing
                )
            ) == 0;

        /// <summary>A fixed per-slot phase in the swing interval, from the seed (so a regiment doesn't swing in step).</summary>
        private static int Phase(int u, ulong seed, int interval)
        {
            uint h = unchecked((uint)u * 2654435761u ^ (uint)seed ^ (uint)(seed >> 32));
            h ^= h >> 15;
            h = unchecked(h * 2246822519u);
            h ^= h >> 13;
            return (int)(h % (uint)interval);
        }

        private readonly struct SwingKernel : IChunkKernel
        {
            private readonly CombatSystem _s;
            private readonly World _world;
            private readonly SpatialHash _hash;
            private readonly ulong _seed;
            private readonly int _tick;

            public SwingKernel(CombatSystem s, World world, SpatialHash hash, ulong seed, int tick)
            {
                _s = s;
                _world = world;
                _hash = hash;
                _seed = seed;
                _tick = tick;
            }

            public void Execute(int start, int end)
            {
                Span<int> neighbours = stackalloc int[MaxNeighbours];
                var w = _world;
                for (int u = start; u < end; u++)
                {
                    _s._strikeTarget[u] = -1;
                    _s._strikeDamage[u] = 0;
                    _s._engaged[u] = false;
                    if (!w.Units.IsAlive(u))
                    {
                        continue;
                    }
                    int type = w.UnitType[u];
                    long reach = _s._typeReachRaw[type];
                    if (reach < 0 || !OnFeet(w.Flags[u]) || !_s._near[w.UnitRegiment[u]])
                    {
                        continue;
                    }
                    var side = w.RegimentSide[w.UnitRegiment[u]];
                    var p = w.Position[u];
                    long radius = _s._typeRadiusRaw[type];
                    int found = _hash.QueryRadius(
                        w,
                        p,
                        Fix.FromRaw(radius + _s._maxRadiusRaw + reach),
                        neighbours
                    );
                    int count = System.Math.Min(found, MaxNeighbours);
                    int best = -1;
                    long bestSq = long.MaxValue;
                    for (int k = 0; k < count; k++)
                    {
                        int j = neighbours[k];
                        if (
                            j == u
                            || !Sides.Hostile(w.RegimentSide[w.UnitRegiment[j]], side)
                            || (w.Flags[j] & UnitFlags.Launched) != 0
                        )
                        {
                            continue;
                        }
                        long dx = w.Position[j].X.Raw - p.X.Raw;
                        long dy = w.Position[j].Y.Raw - p.Y.Raw;
                        long within = radius + _s._typeRadiusRaw[w.UnitType[j]] + reach;
                        long dSq = dx * dx + dy * dy;
                        if (dSq <= within * within && (dSq < bestSq || (dSq == bestSq && j < best)))
                        {
                            best = j;
                            bestSq = dSq;
                        }
                    }
                    if (best < 0)
                    {
                        continue;
                    }
                    _s._engaged[u] = true;
                    int interval = _s._typeInterval[type];
                    if ((_tick + Phase(u, _seed, interval)) % interval != 0)
                    {
                        continue;
                    }
                    var rng = SimRandom.Stream(_seed, SwingSystemId, u, _tick);
                    if (rng.NextUInt(1000) >= (uint)_s._typeHit[type])
                    {
                        continue;
                    }
                    int taken = _s._rules.UnitTypes[w.UnitType[best]].MeleeTakenPermille;
                    _s._strikeTarget[u] = best;
                    _s._strikeDamage[u] = (int)((long)_s._typeDamage[type] * taken / 1000);
                }
            }
        }
    }
}
