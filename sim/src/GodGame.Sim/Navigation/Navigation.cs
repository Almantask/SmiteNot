using System;
using GodGame.Sim.Rules;

namespace GodGame.Sim
{
    /// <summary>
    /// The battle's navigation: terrain, cost fields, the distance to lethal cells, the flow fields regiments follow,
    /// and which field each regiment follows. All of it is derived from the map, the rules and the world (regiment
    /// side and unit type, and the hashed <see cref="FieldSpeed"/> codes), so it needs no place in the state hash or
    /// snapshots: <see cref="AssignRegiments"/> recomputes the assignment every tick, <see cref="RefreshFieldCosts"/>
    /// refreshes the codes from water and mud every <see cref="Ruleset.FieldCostRefreshTicks"/> and rebuilds what they
    /// changed, and <see cref="RebuildFromWorld"/> rebuilds everything after a restore.
    /// <para>
    /// M2 goals are a working default until regiment AI arrives (M7, ai-engineer): attacking regiments march to the
    /// far quarter of the defender's deployment zone, defending regiments hold where they stand.
    /// </para>
    /// </summary>
    public sealed class Navigation
    {
        private int[] _regimentField = new int[0];
        private readonly int[] _classDefenderField = new int[4];
        private CellRect[] _goalScratch = new CellRect[16];

        /// <summary>A working specialist's field leads to the map-aligned block of this many cells square holding its work point.</summary>
        public const int WorkBlockCells = 8;

        /// <summary>An attacking army's shared multi-goal field seeds map-aligned blocks of this many cells square around each living defender (18 m: inside the 30 m engage range, coarse enough to avoid thrashing).</summary>
        public const int TargetBlockCells = 12;

        private const int DefenderGoalsSlotKey = 1;
        private int[] _codes = new int[0]; // scratch: freshly computed speed codes
        private bool _builtFromWorld; // false until the derived data has been built from the world's stored codes
        private CostFields? _dryCosts;
        private FlowField? _dryFootMarch;
        private int _dryBuiltStamp = -1;
        private int _structureVersion;

        public Navigation(MapData map, Ruleset rules, IParallelRunner runner)
        {
            Map = map ?? throw new ArgumentNullException(nameof(map));
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
            Terrain = new Terrain(map);
            Costs = new CostFields(Terrain, rules, runner);
            Lethal = new LethalDistance(Terrain, rules.Hazards.LethalDropMm);
            FlowFields = new FlowFieldSet(Costs);
        }

        public MapData Map { get; }

        public Ruleset Rules { get; }

        public Terrain Terrain { get; }

        public CostFields Costs { get; }

        public FlowFieldSet FlowFields { get; }

        /// <summary>Distance to the nearest lethal cell (cliff tops and the map edge for now).</summary>
        public LethalDistance Lethal { get; }

        /// <summary>
        /// On refresh ticks, computes every cell's <see cref="FieldSpeed"/> codes from the current water and mud (in
        /// parallel rows), writes the changed ones to the world's hashed codes, and rebuilds costs, flow fields and
        /// lethal distances over the rectangle that changed. A world without the fields keeps dry costs.
        /// </summary>
        public void RefreshFieldCosts(TickContext context)
        {
            var fields = context.World.Fields;
            if (
                fields == null
                || fields.Rules.IndexOf(FieldSpeed.FieldId) < 0
                || fields.Rules.Water == null
                || context.Tick % Rules.FieldCostRefreshTicks != 0
            )
            {
                return;
            }
            var stored = fields.Get(FieldSpeed.FieldId).Values;
            if (_codes.Length != stored.Length)
            {
                _codes = new int[stored.Length];
            }
            context.Runner.For(
                Terrain.Rows,
                CostFields.RowsPerChunk,
                new CodeKernel(fields, Rules, Terrain, _codes, Terrain.Columns)
            );
            // Serial, in cell order: copy what changed and grow the rectangle around it.
            int minX = int.MaxValue;
            int minY = int.MaxValue;
            int maxX = -1;
            int maxY = -1;
            var log = context.World.Causes;
            var depthGrid = fields.Get(WaterModel.Depth);
            for (int y = 0; y < Terrain.Rows; y++)
            {
                int row = y * Terrain.Columns;
                for (int x = 0; x < Terrain.Columns; x++)
                {
                    int code = _codes[row + x];
                    if (
                        !FieldSpeed.Significant(
                            stored[row + x],
                            code,
                            Rules.FieldCostHysteresisPermille
                        )
                    )
                    {
                        continue; // S1's cost hysteresis: small speed drifts wait for a real change
                    }
                    // Tick 0 only learns the map's settled water: a river that already sweeps soldiers didn't overflow.
                    if (
                        log != null
                        && context.Tick > 0
                        && FieldSpeed.Code(code, MovementClass.Foot) == FieldSpeed.Swept
                        && FieldSpeed.Code(stored[row + x], MovementClass.Foot) != FieldSpeed.Swept
                    )
                    {
                        // The first cell of a water tile to sweep foot soldiers: the river overflowed here (S1 12).
                        int tile = depthGrid.TileOf(x, y);
                        if (log.TileOverflowed[tile] == CauseLog.None)
                        {
                            log.TileOverflowed[tile] = log.Add(
                                CauseKind.RiverOverflowed,
                                context.Tick,
                                tile,
                                0,
                                log.TileTag[tile]
                            );
                        }
                    }
                    stored[row + x] = code;
                    minX = System.Math.Min(minX, x);
                    maxX = System.Math.Max(maxX, x);
                    minY = System.Math.Min(minY, y);
                    maxY = y;
                }
            }
            if (maxX < 0)
            {
                return;
            }
            var dirty = new CellRect(minX, minY, maxX, maxY);
            Costs.UseFieldCodes(stored);
            Lethal.UseFieldCodes(stored);
            Costs.Rebuild(dirty, context.Runner);
            _routes?.Update(dirty); // the route checker's coarse cells follow the water
            FlowFields.Repair(dirty, context.Runner);
            Lethal.Rebuild(dirty);
        }

        /// <summary>
        /// Rebuilds costs, lethal distances and every flow field from the world's stored speed codes: after a snapshot
        /// restore, when the codes may differ from what the derived data was built from.
        /// </summary>
        public void RebuildFromWorld(World world, IParallelRunner runner)
        {
            _builtFromWorld = true;
            _structureVersion = unchecked(_structureVersion + 1);
            // The ground: the played map plus whatever soldiers dug and filled before this moment.
            Terrain.ResetHeights(Map.HeightMm);
            // Decks: the map's, the battle-made ones rebuilt from the world, and which have failed; cleared boulders open.
            Terrain.ResetDecks();
            var structures = world.Structures;
            if (structures != null)
            {
                for (int s = structures.StaticCount; s < structures.Count; s++)
                {
                    AddDeck(structures, s);
                }
                for (int s = 0; s < structures.Count; s++)
                {
                    Terrain.SetBroken(s, structures.Broken[s]);
                }
            }
            for (int b = 0; b < world.Ground.ClearedCount; b++)
            {
                foreach (int cell in Map.Boulders[world.Ground.ClearedAt(b)].Cells)
                {
                    Terrain.Unblock(cell);
                }
            }
            // Battle-made blockers (S2 13.2), in the order they were made; cleared ones stay off.
            Terrain.ResetBlockers();
            var blockers = world.Blockers;
            for (int b = 0; b < blockers.Count; b++)
            {
                if (!blockers.IsCleared(b))
                {
                    Stamp(blockers, b);
                }
            }
            var ground = world.Ground;
            for (int i = 0; i < ground.Count; i++)
            {
                int cell = ground.CellAt(i);
                Terrain.SetHeight(
                    cell % Terrain.Columns,
                    cell / Terrain.Columns,
                    ground.HeightAt(i)
                );
            }
            _routes = null; // rebuilt from the new costs on the next edit
            var fields = world.Fields;
            int[]? codes =
                fields != null && fields.Rules.IndexOf(FieldSpeed.FieldId) >= 0
                    ? fields.Get(FieldSpeed.FieldId).Values
                    : null;
            Costs.UseFieldCodes(codes);
            Lethal.UseFieldCodes(codes);
            Costs.RebuildAll(runner);
            FlowFields.RebuildAll(runner);
            Lethal.Rebuild(Terrain.All);
        }

        /// <summary>Builds from the world's codes once, the first time navigation runs on it.</summary>
        public void EnsureBuiltFromWorld(World world, IParallelRunner runner)
        {
            if (!_builtFromWorld)
            {
                RebuildFromWorld(world, runner);
            }
        }

        private Reachability? _routes;
        private int[] _oldHeights = new int[0];

        /// <summary>
        /// Applies a batch of soldier-made ground edits mid-battle (spec S2 14.1): sets the heights, rebuilds the cost
        /// fields over what they dirtied and, when <paramref name="checkRoutes"/>, runs the reachability check with the
        /// batch applied. A batch that would close the last route or break the 2× cap for any class of either army is
        /// undone and skipped (false), unless the route was already closed without it (a flood, say), which isn't the
        /// batch's doing. A kept batch is recorded in the world, the flow fields and lethal distances are repaired, and
        /// the water tiles over it wake. Serial, in the caller's fixed order.
        /// </summary>
        public bool ApplyGroundEdit(
            TickContext context,
            int[] cells,
            int[] heightsMm,
            int count,
            bool checkRoutes
        )
        {
            if (count == 0)
            {
                return true;
            }
            if (_oldHeights.Length < count)
            {
                _oldHeights = new int[count];
            }
            int minX = int.MaxValue;
            int minY = int.MaxValue;
            int maxX = -1;
            int maxY = -1;
            for (int k = 0; k < count; k++)
            {
                int x = cells[k] % Terrain.Columns;
                int y = cells[k] / Terrain.Columns;
                _oldHeights[k] = Terrain.HeightMm(x, y);
                minX = System.Math.Min(minX, x);
                minY = System.Math.Min(minY, y);
                maxX = System.Math.Max(maxX, x);
                maxY = System.Math.Max(maxY, y);
            }
            var dirty = Terrain.DirtyAround(minX, minY, maxX, maxY);
            Set(cells, heightsMm, count);
            Costs.Rebuild(dirty, context.Runner);
            if (!checkRoutes)
            {
                _routes?.Update(dirty);
            }
            if (checkRoutes && Map.DeploymentZones.Count >= 2)
            {
                if (_routes == null)
                {
                    _routes = new Reachability(Costs, Map, Rules.Routes);
                }
                else
                {
                    _routes.Update(dirty);
                }
                if (!_routes.Check(context.Runner).Ok)
                {
                    Set(cells, _oldHeights, count);
                    Costs.Rebuild(dirty, context.Runner);
                    _routes.Update(dirty);
                    if (_routes.Check(context.Runner).Ok)
                    {
                        // The batch closes a route that was open: skipped, leaving a gap (S2 14.1).
                        FlowFields.Repair(dirty, context.Runner);
                        Lethal.Rebuild(dirty);
                        return false;
                    }
                    Set(cells, heightsMm, count);
                    Costs.Rebuild(dirty, context.Runner);
                    _routes.Update(dirty);
                }
            }
            for (int k = 0; k < count; k++)
            {
                context.World.Ground.Set(cells[k], heightsMm[k]);
            }
            FlowFields.Repair(dirty, context.Runner);
            Lethal.Rebuild(dirty);
            var fields = context.World.Fields;
            if (fields != null && fields.Rules.IndexOf(WaterModel.Depth) >= 0)
            {
                var depth = fields.Get(WaterModel.Depth);
                for (int k = 0; k < count; k++)
                {
                    depth.WakeAround(
                        depth.TileOf(cells[k] % Terrain.Columns, cells[k] / Terrain.Columns)
                    );
                }
            }
            return true;
        }

        /// <summary>
        /// A deck segment failed (spec S2 8.4): its cells fall back to the ground and water below. Recomputes their speed
        /// codes at once (no hysteresis: a collapse is never a small drift), rebuilds the costs, the route checker's cells,
        /// the flow fields and the lethal distances around them. Serial, in segment order.
        /// </summary>
        public void SegmentFailed(TickContext context, int segment)
        {
            _structureVersion = unchecked(_structureVersion + 1);
            Terrain.SetBroken(segment, true);
            RefreshCells(context, Terrain.Segment(segment).Cells);
        }

        /// <summary>
        /// A battle-made deck segment (a trestle, a pontoon deck): recorded in the world, laid on the terrain, and its cells
        /// refreshed like a failed one's. Its index, or -1 when the battle has built as many decks as it may.
        /// </summary>
        public int BuildDeck(
            TickContext context,
            StructureKindRules kind,
            int[] cells,
            int deckHeightMm,
            int previous
        )
        {
            var structures = context.World.Structures!;
            long strength =
                (long)cells.Length
                * Terrain.CellSizeMm
                * Terrain.CellSizeMm
                * kind.StrengthKgPerM2
                / 1_000_000;
            int s = structures.AddBattleSegment(
                kind.Index,
                cells,
                deckHeightMm,
                strength,
                previous
            );
            if (s < 0)
            {
                return -1;
            }
            _structureVersion = unchecked(_structureVersion + 1);
            AddDeck(structures, s);
            RefreshCells(context, cells);
            return s;
        }

        /// <summary>Lays a battle-made segment on the terrain from its recorded definition, with its neighbour link.</summary>
        private void AddDeck(StructureStates structures, int s)
        {
            var segment = new DeckSegment(
                Rules.Structures.Kinds[structures.BattleKind[s]],
                structures.BattleCells[s]!,
                structures.BattleMaxStrength[s],
                structures.BattleDeckHeight[s]
            );
            int previous = structures.BattlePrevious[s];
            // Only battle-made decks link both ways: the map's segments are shared with every simulation of this map
            // (live and preview), so they are never changed.
            if (previous >= structures.StaticCount)
            {
                segment.Neighbours = new[] { previous };
                var before = Terrain.Segment(previous);
                var links = new int[before.Neighbours.Length + 1];
                Array.Copy(before.Neighbours, links, before.Neighbours.Length);
                links[links.Length - 1] = s;
                before.Neighbours = links;
            }
            int added = Terrain.AddSegment(segment);
            if (added != s)
            {
                throw new InvalidOperationException("Battle-made decks were laid out of order.");
            }
        }

        /// <summary>
        /// A battle-made blocker (spec S2 13.2: a wreck, a felled tree): recorded in the world and stamped on its cells at
        /// once, so every later step of this tick reads the same navigation a restore would rebuild. Battle-made, so it
        /// skips the route check (brief, 2026-10-09). Its index, or -1 when the battle has made as many as it may.
        /// </summary>
        public int AddBlocker(
            TickContext context,
            BlockerKind kind,
            int[] cells,
            byte[] profile,
            int causeEvent
        )
        {
            var blockers = context.World.Blockers;
            int b = blockers.Add(kind, cells, profile, causeEvent);
            if (b < 0)
            {
                return -1;
            }
            _structureVersion = unchecked(_structureVersion + 1);
            Stamp(blockers, b);
            RefreshCells(context, cells);
            if (kind != BlockerKind.Fire && Map.DeploymentZones.Count >= 2)
            {
                // D14: does it close some army's last route for some class? Then foot regiments may clear it.
                if (_routes == null)
                {
                    _routes = new Reachability(Costs, Map, Rules.Routes);
                }
                else
                {
                    var dirty = Bounds(cells);
                    _routes.Update(dirty);
                }
                blockers.SetClosesRoute(b, !_routes.Check(context.Runner).Ok);
            }
            return b;
        }

        private CellRect Bounds(int[] cells)
        {
            int minX = int.MaxValue;
            int minY = int.MaxValue;
            int maxX = -1;
            int maxY = -1;
            foreach (int cell in cells)
            {
                minX = System.Math.Min(minX, cell % Terrain.Columns);
                maxX = System.Math.Max(maxX, cell % Terrain.Columns);
                minY = System.Math.Min(minY, cell / Terrain.Columns);
                maxY = System.Math.Max(maxY, cell / Terrain.Columns);
            }
            return Terrain.DirtyAround(minX, minY, maxX, maxY);
        }

        /// <summary>Clears a battle-made blocker (spec S2 13.2, D14): its cells go back to the map's, with any other blocker on them.</summary>
        public void ClearBlocker(TickContext context, int b)
        {
            var blockers = context.World.Blockers;
            if (blockers.IsCleared(b))
            {
                return;
            }
            _structureVersion = unchecked(_structureVersion + 1);
            blockers.Clear(b);
            var cells = blockers.Cells(b);
            foreach (int cell in cells)
            {
                Terrain.UnstampBlocker(cell);
                Terrain.SetBurning(cell, false);
            }
            // Re-stamp the others that share a cell, in the order they were made (a few blockers: a linear scan).
            for (int other = 0; other < blockers.Count; other++)
            {
                if (blockers.IsCleared(other))
                {
                    continue;
                }
                var theirs = blockers.Cells(other);
                var profile = blockers.Profile(other);
                for (int k = 0; k < theirs.Length; k++)
                {
                    if (Array.IndexOf(cells, theirs[k]) >= 0)
                    {
                        Terrain.StampBlocker(
                            theirs[k],
                            BlockerCodes(blockers.Kind(other), profile[k])
                        );
                        if (blockers.Kind(other) == BlockerKind.Fire)
                        {
                            Terrain.SetBurning(theirs[k], true);
                        }
                    }
                }
            }
            RefreshCells(context, cells);
        }

        /// <summary>The packed crossing codes of a blocker's cell (<see cref="FieldSpeed"/>), from terrain.json's battle-made blockers.</summary>
        public int BlockerCodes(BlockerKind kind, byte profile)
        {
            var rules = BlockerRulesFor(kind, profile);
            if (rules == null)
            {
                return FieldSpeed.Closed | FieldSpeed.Closed << 8 | FieldSpeed.Closed << 16;
            }
            var crossing =
                profile == 1 && rules.CrownPermille != null
                    ? rules.CrownPermille
                    : rules.CrossingPermille;
            return FieldSpeed.CodeForPermille(crossing[0])
                | FieldSpeed.CodeForPermille(crossing[1]) << 8
                | FieldSpeed.CodeForPermille(crossing[2]) << 16;
        }

        /// <summary>The rules of a blocker's cell profile, or null (closed to every class) where the rules set none.</summary>
        public BlockerRules? BlockerRulesFor(BlockerKind kind, byte profile) =>
            kind switch
            {
                BlockerKind.Wreck => Rules.Terrain.Wreck,
                BlockerKind.FelledTree => Rules.Terrain.FelledTree,
                _ => Rules.Terrain.Fire,
            };

        private void Stamp(Blockers blockers, int b)
        {
            var cells = blockers.Cells(b);
            var profile = blockers.Profile(b);
            for (int k = 0; k < cells.Length; k++)
            {
                Terrain.StampBlocker(cells[k], BlockerCodes(blockers.Kind(b), profile[k]));
                if (blockers.Kind(b) == BlockerKind.Fire)
                {
                    Terrain.SetBurning(cells[k], true);
                }
            }
        }

        /// <summary>A cleared boulder (Engineers, S2 14.7): its cells open and drop to the ground under it.</summary>
        public void ClearBoulder(TickContext context, int boulder)
        {
            _structureVersion = unchecked(_structureVersion + 1);
            var spec = Map.Boulders[boulder];
            foreach (int cell in spec.Cells)
            {
                Terrain.Unblock(cell);
            }
            ApplyGroundEdit(
                context,
                spec.Cells,
                spec.GroundHeights,
                spec.Cells.Length,
                checkRoutes: false
            );
            RefreshCells(context, spec.Cells);
        }

        /// <summary>
        /// Recomputes the speed codes of cells whose deck changed (no hysteresis: a deck is never a small drift), then
        /// rebuilds costs, the route checker's cells, flow fields and lethal distances around them.
        /// </summary>
        private void RefreshCells(TickContext context, int[] cells)
        {
            if (cells.Length == 0)
            {
                return;
            }
            int minX = int.MaxValue;
            int minY = int.MaxValue;
            int maxX = -1;
            int maxY = -1;
            foreach (int cell in cells)
            {
                int x = cell % Terrain.Columns;
                int y = cell / Terrain.Columns;
                minX = System.Math.Min(minX, x);
                minY = System.Math.Min(minY, y);
                maxX = System.Math.Max(maxX, x);
                maxY = System.Math.Max(maxY, y);
            }
            var fields = context.World.Fields;
            if (
                fields != null
                && fields.Rules.IndexOf(FieldSpeed.FieldId) >= 0
                && fields.Rules.Water != null
            )
            {
                var stored = fields.Get(FieldSpeed.FieldId).Values;
                var depth = fields.Get(WaterModel.Depth);
                var mud = fields.Get(GroundModel.Mud);
                foreach (int cell in cells)
                {
                    stored[cell] = FieldSpeed.CellCodes(
                        fields,
                        depth,
                        mud,
                        Rules,
                        Terrain.CellSizeMm,
                        fields.Rules.Water.DryDepthUm,
                        cell % Terrain.Columns,
                        cell / Terrain.Columns,
                        Terrain
                    );
                }
                Costs.UseFieldCodes(stored);
                Lethal.UseFieldCodes(stored);
            }
            var dirty = Terrain.DirtyAround(minX, minY, maxX, maxY);
            Costs.Rebuild(dirty, context.Runner);
            _routes?.Update(dirty);
            FlowFields.Repair(dirty, context.Runner);
            Lethal.Rebuild(dirty);
        }

        private void Set(int[] cells, int[] heightsMm, int count)
        {
            for (int k = 0; k < count; k++)
            {
                Terrain.SetHeight(
                    cells[k] % Terrain.Columns,
                    cells[k] / Terrain.Columns,
                    heightsMm[k]
                );
            }
        }

        private readonly struct CodeKernel : IChunkKernel
        {
            private readonly FieldStore _fields;
            private readonly FieldGrid _depth;
            private readonly FieldGrid _mud;
            private readonly Ruleset _rules;
            private readonly int _cellSizeMm;
            private readonly int _dryDepthUm;
            private readonly int[] _codes;
            private readonly int _columns;

            private readonly Terrain _terrain;

            public CodeKernel(
                FieldStore fields,
                Ruleset rules,
                Terrain terrain,
                int[] codes,
                int columns
            )
            {
                _terrain = terrain;
                int cellSizeMm = terrain.CellSizeMm;
                _fields = fields;
                _depth = fields.Get(WaterModel.Depth);
                _mud = fields.Get(GroundModel.Mud);
                _rules = rules;
                _cellSizeMm = cellSizeMm;
                _dryDepthUm = fields.Rules.Water!.DryDepthUm;
                _codes = codes;
                _columns = columns;
            }

            // Each chunk writes only its own rows.
            public void Execute(int start, int end)
            {
                for (int y = start; y < end; y++)
                {
                    for (int x = 0; x < _columns; x++)
                    {
                        _codes[y * _columns + x] = FieldSpeed.CellCodes(
                            _fields,
                            _depth,
                            _mud,
                            _rules,
                            _cellSizeMm,
                            _dryDepthUm,
                            x,
                            y,
                            _terrain
                        );
                    }
                }
            }
        }

        /// <summary>The flow field a regiment follows, or null when it holds its ground.</summary>
        public FlowField? FieldOf(int regiment)
        {
            int index = regiment < _regimentField.Length ? _regimentField[regiment] : -1;
            return index < 0 ? null : FlowFields[index];
        }

        /// <summary>
        /// Gives every live regiment its goal and builds any flow field not built yet (in parallel, one field per
        /// chunk). Regiments are visited in slot order, so new fields are added in the same order everywhere.
        /// </summary>
        public void AssignRegiments(World world, IParallelRunner runner)
        {
            if (_regimentField.Length < world.Regiments.Capacity)
            {
                _regimentField = new int[world.Regiments.Capacity];
            }
            for (int r = 0; r < _regimentField.Length; r++)
            {
                _regimentField[r] = -1;
            }
            for (int c = 0; c < _classDefenderField.Length; c++)
            {
                _classDefenderField[c] = -2;
            }
            bool hasTarget = TryZone(Side.Defender, out var target);
            var goal = hasTarget ? Terrain.CellsOf(FarQuarter(target)) : default;
            for (int r = 0; r < world.Regiments.HighWater; r++)
            {
                if (!world.Regiments.IsAlive(r))
                {
                    continue;
                }
                var movementClass = Rules.UnitTypes[world.RegimentUnitType[r]].MovementClass;
                if (world.Army.Order[r] == RegimentOrder.Rout)
                {
                    // Routed: run for the side's retreat edge, the map edge nearest its zone (S2 7.2).
                    _regimentField[r] = FlowFields.GetOrAdd(
                        movementClass,
                        RetreatEdge(world.RegimentSide[r])
                    );
                    continue;
                }
                if (world.Army.Order[r] == RegimentOrder.Work)
                {
                    // A specialist at work (S2 14): a field to the block holding its work point, so it gets there round
                    // whatever stands between; the block (WorkBlockCells square, map-aligned) lets successive points share a
                    // field. Inside it, the officer walks straight to the point.
                    Terrain.CellOf(world.Army.Point[r], out int px, out int py);
                    int bx = px / WorkBlockCells * WorkBlockCells;
                    int by = py / WorkBlockCells * WorkBlockCells;
                    var block = new CellRect(
                        bx,
                        by,
                        System.Math.Min(Terrain.Columns - 1, bx + WorkBlockCells - 1),
                        System.Math.Min(Terrain.Rows - 1, by + WorkBlockCells - 1)
                    );
                    if (AnyPassable(movementClass, block))
                    {
                        _regimentField[r] = FlowFields.GetOrAdd(movementClass, block);
                        continue;
                    }
                }
                if (world.RegimentSide[r] != Side.Attacker || !hasTarget)
                {
                    continue;
                }
                int defenderField = _classDefenderField[(int)movementClass];
                if (defenderField == -2)
                {
                    defenderField = ResolveDefenderField(world, movementClass);
                    _classDefenderField[(int)movementClass] = defenderField;
                }
                if (defenderField >= 0)
                {
                    _regimentField[r] = defenderField;
                    continue;
                }
                // A far quarter this class can't stand in at all (a lake, a cliff) would leave the field without a
                // goal: march for the whole zone instead, which the reachability check measures too.
                var classGoal = AnyPassable(movementClass, goal) ? goal : Terrain.CellsOf(target);
                _regimentField[r] = FlowFields.GetOrAdd(movementClass, classGoal);
            }
            FlowFields.BuildPending(runner);
        }

        /// <summary>
        /// Builds or reuses the single shared multi-goal field for <paramref name="movementClass"/> targeting every
        /// living, unwiped defender regiment's coarse block, so attackers converge on the defenders rather than
        /// marching past them into an empty corner of the defender zone. Returns -1 when no passable defender blocks
        /// exist (attacker-only maps keep the far-quarter zone goal).
        /// </summary>
        private int ResolveDefenderField(World world, MovementClass movementClass)
        {
            int count = 0;
            for (int e = 0; e < world.Regiments.HighWater; e++)
            {
                if (
                    !world.Regiments.IsAlive(e)
                    || world.RegimentSide[e] != Side.Defender
                    || world.RegimentAlive[e] == 0
                    || world.Army.Wiped[e]
                )
                {
                    continue;
                }
                int anchor = world.RegimentAnchor[e];
                if (anchor < 0 || !world.Units.IsAlive(anchor))
                {
                    continue;
                }
                Terrain.CellOf(world.Position[anchor], out int px, out int py);
                int bx = px / TargetBlockCells * TargetBlockCells;
                int by = py / TargetBlockCells * TargetBlockCells;
                var block = new CellRect(
                    bx,
                    by,
                    System.Math.Min(Terrain.Columns - 1, bx + TargetBlockCells - 1),
                    System.Math.Min(Terrain.Rows - 1, by + TargetBlockCells - 1)
                );
                if (!AnyPassable(movementClass, block))
                {
                    block = new CellRect(
                        System.Math.Max(0, bx - TargetBlockCells),
                        System.Math.Max(0, by - TargetBlockCells),
                        System.Math.Min(Terrain.Columns - 1, bx + 2 * TargetBlockCells - 1),
                        System.Math.Min(Terrain.Rows - 1, by + 2 * TargetBlockCells - 1)
                    );
                    if (!AnyPassable(movementClass, block))
                    {
                        continue;
                    }
                }
                if (count == _goalScratch.Length)
                {
                    Array.Resize(ref _goalScratch, _goalScratch.Length * 2);
                }
                _goalScratch[count++] = block;
            }
            if (count == 0)
            {
                return -1;
            }
            // Canonical total order (insertion sort) + deduplication so the goal list is a pure function of world state.
            for (int i = 1; i < count; i++)
            {
                var key = _goalScratch[i];
                int j = i - 1;
                while (j >= 0 && CompareRect(_goalScratch[j], key) > 0)
                {
                    _goalScratch[j + 1] = _goalScratch[j];
                    j--;
                }
                _goalScratch[j + 1] = key;
            }
            int unique = 1;
            for (int i = 1; i < count; i++)
            {
                if (CompareRect(_goalScratch[i], _goalScratch[unique - 1]) != 0)
                {
                    _goalScratch[unique++] = _goalScratch[i];
                }
            }
            return FlowFields.GetOrUpdateMultiGoal(
                movementClass,
                DefenderGoalsSlotKey,
                _goalScratch.AsSpan(0, unique)
            );
        }

        private static int CompareRect(CellRect a, CellRect b)
        {
            int c = a.MinY.CompareTo(b.MinY);
            if (c != 0)
            {
                return c;
            }
            c = a.MinX.CompareTo(b.MinX);
            if (c != 0)
            {
                return c;
            }
            c = a.MaxY.CompareTo(b.MaxY);
            return c != 0 ? c : a.MaxX.CompareTo(b.MaxX);
        }

        /// <summary>
        /// The attackers' march field for a movement class (the far quarter of the defender zone, as regiments get), built
        /// now if no regiment of that class needed it yet: the Pontoon Train reads the army's foot path, not its own. Null
        /// on a map without a defender zone.
        /// </summary>
        public FlowField? MarchField(MovementClass movementClass, IParallelRunner runner)
        {
            if (!TryZone(Side.Defender, out var target))
            {
                return null;
            }
            var goal = Terrain.CellsOf(FarQuarter(target));
            if (!AnyPassable(movementClass, goal))
            {
                goal = Terrain.CellsOf(target);
            }
            int index = FlowFields.GetOrAdd(movementClass, goal);
            FlowFields.BuildPending(runner);
            return FlowFields[index];
        }

        /// <summary>
        /// The attackers' foot march field over dry terrain (water and mud ignored; slopes, blockers and standing decks kept),
        /// built lazily when a flooded river severs the live foot field so a Pontoon Train can still find the crossing ahead.
        /// </summary>
        public FlowField? DryFootMarchField(IParallelRunner runner)
        {
            if (!TryZone(Side.Defender, out var target))
            {
                return null;
            }
            int stamp = unchecked(Terrain.Version * 397 ^ _structureVersion);
            if (_dryCosts == null)
            {
                _dryCosts = new CostFields(Terrain, Rules, runner);
            }
            else if (_dryBuiltStamp != stamp)
            {
                _dryCosts.RebuildAll(runner);
            }
            if (_dryFootMarch == null)
            {
                var goal = Terrain.CellsOf(FarQuarter(target));
                bool any = false;
                for (int y = goal.MinY; y <= goal.MaxY && !any; y++)
                {
                    for (int x = goal.MinX; x <= goal.MaxX && !any; x++)
                    {
                        any = _dryCosts.Cost(MovementClass.Foot, x, y) != CostFields.Impassable;
                    }
                }
                if (!any)
                {
                    goal = Terrain.CellsOf(target);
                }
                _dryFootMarch = new FlowField(_dryCosts, MovementClass.Foot, goal);
            }
            if (_dryBuiltStamp != stamp || _dryFootMarch.BuiltFromRebuild != _dryCosts.RebuildCount)
            {
                _dryFootMarch.Rebuild();
                _dryBuiltStamp = stamp;
            }
            return _dryFootMarch;
        }

        /// <summary>
        /// The quarter of the defender's zone farthest from the attacker's (along the axis the zones are furthest
        /// apart on): the attackers march through the zone rather than stopping at its edge, so arriving regiments
        /// spread into it instead of piling up at the border and backing up the road. A working default until regiment
        /// AI chooses real targets (M7).
        /// </summary>
        private RectMm FarQuarter(RectMm target)
        {
            if (!TryZone(Side.Attacker, out var from))
            {
                return target;
            }
            long dx = ((long)target.MinX + target.MaxX) - ((long)from.MinX + from.MaxX);
            long dy = ((long)target.MinY + target.MaxY) - ((long)from.MinY + from.MaxY);
            int quarterX = System.Math.Max(1, target.Width / 4);
            int quarterY = System.Math.Max(1, target.Depth / 4);
            if (System.Math.Abs(dx) >= System.Math.Abs(dy))
            {
                return dx >= 0
                    ? new RectMm(target.MaxX - quarterX, target.MinY, target.MaxX, target.MaxY)
                    : new RectMm(target.MinX, target.MinY, target.MinX + quarterX, target.MaxY);
            }
            return dy >= 0
                ? new RectMm(target.MinX, target.MaxY - quarterY, target.MaxX, target.MaxY)
                : new RectMm(target.MinX, target.MinY, target.MaxX, target.MinY + quarterY);
        }

        /// <summary>
        /// The one-cell band along the map edge nearest the side's deployment zone (west, east, south, north on ties,
        /// as the reachability check picks it); the west edge for a side without a zone.
        /// </summary>
        public CellRect RetreatEdge(Side side)
        {
            int edge = 0;
            if (TryZone(side, out var zone))
            {
                long best = zone.MinX;
                long east = Map.WidthMm - zone.MaxX;
                long south = zone.MinY;
                long north = Map.DepthMm - zone.MaxY;
                if (east < best)
                {
                    edge = 1;
                    best = east;
                }
                if (south < best)
                {
                    edge = 2;
                    best = south;
                }
                if (north < best)
                {
                    edge = 3;
                }
            }
            int maxX = Terrain.Columns - 1;
            int maxY = Terrain.Rows - 1;
            switch (edge)
            {
                case 0:
                    return new CellRect(0, 0, 0, maxY);
                case 1:
                    return new CellRect(maxX, 0, maxX, maxY);
                case 2:
                    return new CellRect(0, 0, maxX, 0);
                default:
                    return new CellRect(0, maxY, maxX, maxY);
            }
        }

        private bool AnyPassable(MovementClass movementClass, CellRect cells)
        {
            for (int y = cells.MinY; y <= cells.MaxY; y++)
            {
                for (int x = cells.MinX; x <= cells.MaxX; x++)
                {
                    if (Costs.Cost(movementClass, x, y) != CostFields.Impassable)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private bool TryZone(Side side, out RectMm area)
        {
            foreach (var zone in Map.DeploymentZones)
            {
                if (zone.Side == side)
                {
                    area = zone.Area;
                    return true;
                }
            }
            area = default;
            return false;
        }
    }

    /// <summary>The navigation step: regiment goals and flow fields, before movement reads them.</summary>
    public sealed class NavigationSystem : ISimSystem, IRestoreAware
    {
        private readonly Navigation _navigation;

        public NavigationSystem(Navigation navigation)
        {
            _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        }

        public TickStep Step => TickStep.Navigation;

        public TickRate Rate => TickRate.EveryTick;

        public void Run(TickContext context)
        {
            // The first run treats the start like a restore: whatever codes the world starts with, the costs match them.
            _navigation.EnsureBuiltFromWorld(context.World, context.Runner);
            _navigation.RefreshFieldCosts(context);
            _navigation.AssignRegiments(context.World, context.Runner);
        }

        public void AfterRestore(TickContext context)
        {
            _navigation.RebuildFromWorld(context.World, context.Runner);
            // The regiment AI step runs before this one and reads which field each regiment follows (the Fascine
            // Carriers' path), so a restored world gets the assignment a live run would have from its last tick.
            _navigation.AssignRegiments(context.World, context.Runner);
        }
    }
}
