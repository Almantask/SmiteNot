using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using GodGame.Bridge;
using GodGame.Sim;
using GodGame.Sim.Math;
using GodGame.Sim.Rules;
using GodGame.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using Terrain = GodGame.Sim.Terrain;

namespace GodGame.Rendering
{
    /// <summary>
    /// Playable strategy puzzle &amp; sandbox planning view: edits the 3-layer plan (<see cref="PlanEditor"/>) while
    /// <see cref="PreviewWorker"/> fills the deterministic future in the background, scrubs the timeline, previews
    /// attacker routes and 100 m range rings, commits to watch the battle at 1×/2×/4×, and presents 3-star results
    /// and Chapter 0 level progression. Unity writes only plans and reads simulation state.
    /// </summary>
    public sealed class PlanningView : MonoBehaviour
    {
        [SerializeField]
        private string _mapId = "m3-river";

        [SerializeField]
        private string _planFile = "m3-river-two-thousand.json";

        [SerializeField]
        private string _levelFile = "";

        [SerializeField]
        private Shader _unitShader;

        [SerializeField]
        private Shader _groundShader;

        [SerializeField]
        private Shader _waterShader;

        [SerializeField]
        private Shader _lineShader;

        [SerializeField]
        private Shader _deckShader;

        [SerializeField]
        private Shader _markerShader;

        [SerializeField]
        private Shader _rainShader;

        [SerializeField]
        private Shader _skyShader;

        [SerializeField]
        private Shader _skirtShader;

        [SerializeField]
        private Shader _shadowShader;

        [SerializeField]
        private Shader _bannerShader;

        [SerializeField]
        private PanelSettings _panelSettings;

        [SerializeField]
        private StrategicCamera _camera;

        [SerializeField]
        private Mesh[] _unitMeshes;

        [SerializeField]
        private Mesh[] _unitMeshesLod2;

        [SerializeField]
        private UnitVatData[] _unitVats;

        [SerializeField]
        private Mesh _wreckMesh;

        [SerializeField]
        private Mesh _treeMesh;

        [SerializeField]
        private Mesh _felledTrunkMesh;

        [SerializeField]
        private Mesh _fireMesh;

        [SerializeField]
        private Mesh _boulderMesh;

        [SerializeField]
        private Mesh _hedgerowMesh;

        [SerializeField]
        private Mesh _wallDrystoneMesh;

        [SerializeField]
        private Mesh _herdPenMesh;

        [SerializeField]
        private Mesh _woodenBridgeMesh;

        [SerializeField]
        private Mesh _footbridgeMesh;

        private enum ToolMode
        {
            Move,
            Power,
            Piece,
            Ditch,
        }

        private enum DragCastMode
        {
            None,
            MovePosition,
            AimHeading,
        }

        private sealed class ToolSlot
        {
            public ToolMode Mode;
            public string Id;
            public Button Button;
            public int Hotkey;
        }

        private static readonly string[] SandboxPowers =
        {
            "rain",
            "rot",
            "lightning",
            "wind-shift",
        };

        private static readonly string[] SandboxPieces =
        {
            "boulder",
            "channel",
            "hedgerow",
            "drystone-wall",
            "wooden-bridge",
            "ridge",
            "grove",
            "herd",
        };

        private string _repoRoot;
        private Ruleset _rules;
        private MapData _map;
        private LevelData _level;
        private int _seed = 1;
        private ulong _activePlayedMapHash;
        private Terrain _terrain;
        private PlanEditor _editor;
        private BattlePlan _loadedPlan;
        private PreviewWorker _worker;
        private TrackReader _reader;
        private TrackReader _ghostReader;
        private PlaybackTrack _ghostTrack;
        private BattlePlan _shownPlan;
        private ulong _routePlanHash;

        private readonly List<LevelMenuEntry> _campaignEntries = new List<LevelMenuEntry>();
        private readonly List<LevelMenuEntry> _sandboxEntries = new List<LevelMenuEntry>();

        private UnitCapsuleRenderer _units;
        private UnitCapsuleRenderer _ghost;
        private DeckRenderer _deckRenderer;
        private WorldMarkerRenderer _worldMarkers;
        private StructureSnapshot _structures;
        private RegimentSnapshot _regiments;
        private BlockerSnapshot _blockers;
        private StrikeSnapshot _strikes;
        private HerdSnapshot _herds;
        private HerdSnapshot _scrubHerds;

        private readonly List<WreckCellInstance> _wreckInstances = new List<WreckCellInstance>();
        private readonly List<StoneLandingInstance> _salvoInstances =
            new List<StoneLandingInstance>();
        private readonly List<TreePropInstance> _treeInstances = new List<TreePropInstance>();
        private readonly List<FelledTreeInstance> _felledTreeInstances =
            new List<FelledTreeInstance>();
        private readonly List<FireCellInstance> _fireInstances = new List<FireCellInstance>();
        private readonly List<LightningStrikeInstance> _strikeInstances =
            new List<LightningStrikeInstance>();
        private readonly List<HerdMarkerInstance> _herdInstances = new List<HerdMarkerInstance>();
        private readonly List<BoulderPropInstance> _boulderInstances =
            new List<BoulderPropInstance>();
        private readonly List<LineBarrierInstance> _barrierInstances =
            new List<LineBarrierInstance>();
        private readonly List<HerdPenPropInstance> _herdPenInstances =
            new List<HerdPenPropInstance>();
        private readonly List<RainCastInstance> _rainInstances = new List<RainCastInstance>();
        private readonly List<FlyingStoneInstance> _flyingStoneInstances =
            new List<FlyingStoneInstance>();
        private readonly List<ArrowVolleyInstance> _arrowInstances =
            new List<ArrowVolleyInstance>();
        private readonly List<RegimentBannerInstance> _bannerInstances =
            new List<RegimentBannerInstance>();
        private readonly Dictionary<int, int> _crushCountsScratch = new Dictionary<int, int>();

        private FieldUpload _fields;
        private uint[] _fieldCells;
        private int _fieldTick = -1;
        private PlaybackTrack _fieldTrack;
        private Texture2D _overlayTexture;
        private Texture2D _terrainMask;
        private Color32[] _overlayPixels;
        private bool _overlayDirty = true;
        private int _lastOverlayTick = int.MinValue;
        private int _lastOverlayCauses = -1;
        private PlaybackTrack _lastOverlayTrack;
        private bool _lastOverlayLanding;
        private bool _lastOverlayStrain;
        private Material _groundMaterial;
        private Material _waterMaterial;
        private Material _skirtMaterial;
        private Material _skyMaterial;
        private Material _previousSkybox;
        private GameObject _ground;
        private GameObject _water;
        private GameObject _skirt;
        private Mesh _mesh;
        private Mesh _skirtMesh;

        private LineRenderer _objectiveLine;
        private LineRenderer _defenderZoneLine;
        private LineRenderer _cursorPreviewCircle;
        private LineRenderer _rubberBandLine;
        private readonly List<LineRenderer> _rings = new List<LineRenderer>();
        private readonly List<LineRenderer> _castCircles = new List<LineRenderer>();
        private readonly List<LineRenderer> _castCones = new List<LineRenderer>();
        private readonly List<LineRenderer> _routeLines = new List<LineRenderer>();

        private ToolMode _toolMode = ToolMode.Move;
        private string _activePowerId = "rain";
        private string _activePieceId = "boulder";
        private readonly List<ToolSlot> _toolSlots = new List<ToolSlot>();

        private float _scrubSeconds;
        private bool _playing;
        private float _playSpeed = 1f;
        private bool _watchingBattle;
        private bool _showGhost = true;
        private bool _showRoutes = true;
        private bool _showHint;
        private bool _showStrainOverlay;
        private bool _boostMoraleTints;
        private int _radiusMm = 50_000;

        private string _selectedRegiment;
        private string _selectedCast;
        private string _selectedPiece;
        private string _dragRegiment;
        private int _dragRegStartXMm;
        private int _dragRegStartYMm;
        private DragCastMode _dragCastMode;
        private int _dragCastStartXMm;
        private int _dragCastStartYMm;
        private int _dragCastStartHeadingCd;
        private Vector3? _linePieceStart;
        private Vector3? _ditchStart;
        private string _trace = "";
        private string _transientNote = "";
        private float _transientNoteUntil;

        private VisualElement _topBar;
        private Button _levelsButton;
        private Label _titleLabel;
        private Label _clockLabel;
        private Label _fillLabel;
        private Label _outcomeBadge;
        private Label _fpsLabel;
        private Label _warningBanner;
        private Label _tracePanel;

        private VisualElement _objectiveCard;
        private Label _objectiveHeader;
        private Label _briefingLabel;
        private Label _hintLabel;
        private Button _hintButton;
        private VisualElement _questRowsBox;

        private VisualElement _regimentBar;
        private Label _regimentInfoLabel;
        private Button _orderToggleButton;
        private Button _ditchButton;
        private Button _clearDitchButton;

        private VisualElement _bottomDock;
        private VisualElement _toolRow;
        private VisualElement _radiusControls;
        private Label _radiusChip;
        private Button _playButton;
        private Button _speed1Button;
        private Button _speed2Button;
        private Button _speed4Button;
        private Button _commitWatchButton;
        private Button _routesButton;
        private Button _ghostButton;
        private Button _strainButton;
        private Button _moraleButton;

        private ResultsScreen _results;
        private LevelSelectScreen _levelSelect;
        private PlaybackTrack _resultsTrack;
        private int _resultsCausesCount = -1;
        private BattleOutcomeKind _resultsOutcomeStatus = BattleOutcomeKind.Ongoing;
        private int _resultsAutoShownForEdits = -1;

        private VisualElement _bar;
        private VisualElement _filled;
        private VisualElement _cursor;
        private readonly List<VisualElement> _tickMarks = new List<VisualElement>();
        private readonly List<VisualElement> _markers = new List<VisualElement>();
        private string _dragMarker;
        private bool _scrubbing;

        // Unattended checks (players only): -measure-preview <file> times a cast edit's refill and 5 s of scrubbing.
        private string _measureFile;
        private int _measureStage;
        private float _measureStart;
        private readonly List<float> _frameMs = new List<float>();

        // -screenshot <file> [-scrub seconds] [-rings]: once the future is filled, scrub there, capture, quit.
        private string _screenshotFile;
        private float _screenshotScrub = 120f;
        private bool _forceRings;
        private int _screenshotState;

        private void OnEnable()
        {
            _repoRoot = CommandLineValue("-repo") ?? RepoLoader.EditorRepoRoot;
            string cliMap = CommandLineValue("-map");
            string cliPlan = CommandLineValue("-plan");
            string cliLevel = CommandLineValue("-level");
            _measureFile = CommandLineValue("-measure-preview");
            _screenshotFile = CommandLineValue("-screenshot");
            _forceRings = Array.IndexOf(Environment.GetCommandLineArgs(), "-rings") >= 0;
            if (
                float.TryParse(
                    CommandLineValue("-scrub"),
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out float scrub
                )
            )
            {
                _screenshotScrub = scrub;
            }
            if (_screenshotFile != null || _measureFile != null)
            {
                Application.runInBackground = true;
            }

            bool explicitCliTarget =
                cliMap != null
                || cliPlan != null
                || cliLevel != null
                || _screenshotFile != null
                || _measureFile != null
                || !string.IsNullOrEmpty(_levelFile);

            _mapId = cliMap ?? _mapId;
            _planFile = cliPlan ?? _planFile;
            _levelFile = cliLevel ?? _levelFile;

            _rules = RepoLoader.LoadRules(_repoRoot);
            BuildMenuCatalog();

            if (!explicitCliTarget && _campaignEntries.Count > 0)
            {
                _levelFile = _campaignEntries[0].RelativeLevelPath;
            }

            BuildUiShell();
            LoadBattleContext(frameCamera: true);

            if (
                _camera != null
                && TryParseVec3(CommandLineValue("-cam-pos"), out Vector3 camPos)
                && TryParseVec3(CommandLineValue("-cam-look"), out Vector3 camLook)
            )
            {
                _camera.SetCustomPose(camPos, camLook);
            }

            if (!explicitCliTarget && _levelSelect != null && _campaignEntries.Count > 0)
            {
                RefreshLevelSelect();
                _levelSelect.Show();
            }
        }

        private void BuildMenuCatalog()
        {
            _campaignEntries.Clear();
            _sandboxEntries.Clear();

            var relLevels = RepoLoader.ListCampaignLevels(_repoRoot, "chapter-0");
            for (int i = 0; i < relLevels.Count; i++)
            {
                try
                {
                    var header = RepoLoader.LoadLevel(_repoRoot, relLevels[i], null, _rules);
                    _campaignEntries.Add(new LevelMenuEntry(relLevels[i], header));
                }
                catch (Exception e)
                {
                    Debug.LogWarning("Skipping level " + relLevels[i] + ": " + e.Message);
                }
            }

            AddSandboxIfPresent(
                "m5-wide",
                "m5-wide.json",
                "Wide Valley Combined Arms",
                "Groves, cattle herds, siege engines & river crossings"
            );
            AddSandboxIfPresent(
                "m3-river",
                "m3-river-two-thousand.json",
                "River Ford Flood",
                "2,000 soldiers marching across a wide river ford"
            );
            AddSandboxIfPresent(
                "m2-bridge",
                "m2-bridge-ten-thousand.json",
                "Great Gorge Bridge",
                "10,000 soldiers pressing a canyon bridge"
            );
            AddSandboxIfPresent(
                "m5-field",
                "m5-melee.json",
                "Open Field Clash",
                "Infantry, archers & cavalry pitched battle"
            );
        }

        private void AddSandboxIfPresent(
            string mapId,
            string planFile,
            string title,
            string subtitle
        )
        {
            string mapJson = Path.Combine(_repoRoot, "data", "maps", mapId, "map.json");
            string planPath = Path.Combine(_repoRoot, "data", "plans", planFile);
            if (File.Exists(mapJson) && File.Exists(planPath))
            {
                _sandboxEntries.Add(
                    new LevelMenuEntry(null, null, mapId, planFile, title, subtitle)
                );
            }
        }

        private void SwitchToCampaignLevel(string relativeLevelPath)
        {
            _levelFile = relativeLevelPath;
            LoadBattleContext(frameCamera: true);
            RefreshLevelSelect();
        }

        private void SwitchToSandbox(string mapId, string planFile)
        {
            _levelFile = "";
            _mapId = mapId;
            _planFile = planFile;
            LoadBattleContext(frameCamera: true);
            RefreshLevelSelect();
        }

        private void AdvanceToNextCampaignLevel()
        {
            int next = NextCampaignIndex();
            if (next >= 0 && next < _campaignEntries.Count)
            {
                SwitchToCampaignLevel(_campaignEntries[next].RelativeLevelPath);
            }
        }

        private int NextCampaignIndex()
        {
            if (_level == null || string.IsNullOrEmpty(_levelFile))
            {
                return -1;
            }
            for (int i = 0; i < _campaignEntries.Count; i++)
            {
                if (
                    string.Equals(
                        _campaignEntries[i].RelativeLevelPath,
                        _levelFile,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    return i + 1 < _campaignEntries.Count ? i + 1 : -1;
                }
            }
            return -1;
        }

        private void RefreshLevelSelect()
        {
            _levelSelect?.Populate(_campaignEntries, _sandboxEntries, _levelFile);
        }

        private void LoadBattleContext(bool frameCamera)
        {
            DisposeSessionScene();

            BattlePlan plan;
            if (!string.IsNullOrEmpty(_levelFile))
            {
                var header = RepoLoader.LoadLevel(_repoRoot, _levelFile, null, _rules);
                _mapId = header.MapId;
                _map = RepoLoader.LoadMap(_repoRoot, _mapId);
                _level = RepoLoader.LoadLevel(_repoRoot, _levelFile, _map, _rules);
                _planFile = _level.PlanFile;
                _seed = _level.Seed;
                plan = RepoLoader.LoadPlanForLevel(_repoRoot, _level, _map, _rules);
            }
            else
            {
                _map = RepoLoader.LoadMap(_repoRoot, _mapId);
                _level = null;
                _seed = 1;
                plan = RepoLoader.LoadPlan(_repoRoot, _planFile, _map, _rules);
            }

            _loadedPlan = plan;
            _editor = new PlanEditor(plan, _map, _rules, _level, _loadedPlan);
            _selectedRegiment = null;
            _selectedCast = null;
            _selectedPiece = null;
            _dragRegiment = null;
            _dragCastMode = DragCastMode.None;
            _linePieceStart = null;
            _ditchStart = null;
            _scrubSeconds = 0f;
            _playing = false;
            _watchingBattle = false;
            _showHint = false;
            _trace = "";
            _transientNote = "";
            _resultsTrack = null;
            _resultsCausesCount = -1;
            _resultsOutcomeStatus = BattleOutcomeKind.Ongoing;
            _resultsAutoShownForEdits = -1;
            _shownPlan = null;
            _routePlanHash = 0;

            var battle = new Battle(_rules, _map, plan, (ulong)_seed);
            int endTick = _level != null ? _level.Outcome.SunsetTick : PreviewWorker.DefaultEndTick;
            _worker = new PreviewWorker(
                battle,
                new ThreadedRunner(Math.Max(1, SystemInfo.processorCount - 2)),
                new KeyframeStore(512L << 20),
                endTick
            );
            if (_level != null)
            {
                _worker.SetLevelContext(_level, _loadedPlan);
            }
            _worker.Start();

            BuildScene(battle);
            RebuildDynamicTools();
            RebuildTimelineNotches();
            if (_results != null)
            {
                _results.Hide();
                _results.HasNextLevel = NextCampaignIndex() >= 0;
            }
            if (frameCamera && _camera != null)
            {
                _camera.Frame(_map.WidthMm / 1000f, _map.DepthMm / 1000f);
            }
        }

        private void OnDisable()
        {
            DisposeSessionScene();
            if (_skyMaterial != null)
            {
                RenderSettings.skybox = _previousSkybox;
                Destroy(_skyMaterial);
                _skyMaterial = null;
            }
            _results = null;
            _levelSelect = null;
        }

        private void DisposeSessionScene()
        {
            _worker?.Dispose();
            _worker = null;
            _units?.Dispose();
            _units = null;
            _ghost?.Dispose();
            _ghost = null;
            _ghostReader = null;
            _ghostTrack = null;
            _deckRenderer?.Dispose();
            _deckRenderer = null;
            _worldMarkers?.Dispose();
            _worldMarkers = null;
            _fields?.Dispose();
            _fields = null;
            _fieldTrack = null;
            _fieldTick = -1;

            DestroyLine(ref _objectiveLine);
            DestroyLine(ref _defenderZoneLine);
            DestroyLine(ref _cursorPreviewCircle);
            DestroyLine(ref _rubberBandLine);
            DestroyLineList(_rings);
            DestroyLineList(_castCircles);
            DestroyLineList(_castCones);
            DestroyLineList(_routeLines);

            if (_ground != null)
            {
                Destroy(_ground);
                _ground = null;
            }
            if (_water != null)
            {
                Destroy(_water);
                _water = null;
            }
            if (_skirt != null)
            {
                Destroy(_skirt);
                _skirt = null;
            }
            if (_overlayTexture != null)
            {
                Destroy(_overlayTexture);
                _overlayTexture = null;
            }
            if (_terrainMask != null)
            {
                Destroy(_terrainMask);
                _terrainMask = null;
            }
            if (_groundMaterial != null)
            {
                Destroy(_groundMaterial);
                _groundMaterial = null;
            }
            if (_waterMaterial != null)
            {
                Destroy(_waterMaterial);
                _waterMaterial = null;
            }
            if (_skirtMaterial != null)
            {
                Destroy(_skirtMaterial);
                _skirtMaterial = null;
            }
            if (_mesh != null)
            {
                Destroy(_mesh);
                _mesh = null;
            }
            if (_skirtMesh != null)
            {
                Destroy(_skirtMesh);
                _skirtMesh = null;
            }
        }

        private static void DestroyLine(ref LineRenderer line)
        {
            if (line != null)
            {
                Destroy(line.gameObject);
                line = null;
            }
        }

        private static void DestroyLineList(List<LineRenderer> lines)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i] != null)
                {
                    Destroy(lines[i].gameObject);
                }
            }
            lines.Clear();
        }

        private void BuildScene(Battle battle)
        {
            _terrain = new Terrain(battle.PlayedMap);
            _activePlayedMapHash = battle.PlayedMap.Hash;
            int step = _terrain.CellCount > 200_000 ? 2 : 1;
            _mesh = GroundMesh.Build(_terrain, step, out float minH, out float maxH);
            if (_skyMaterial == null)
            {
                Shader resolvedSky =
                    _skyShader != null ? _skyShader : Shader.Find("GodGame/StylizedSky");
                if (resolvedSky != null)
                {
                    _previousSkybox = RenderSettings.skybox;
                    _skyMaterial = new Material(resolvedSky);
                    RenderSettings.skybox = _skyMaterial;
                }
            }
            _groundMaterial = new Material(_groundShader);
            GroundMesh.BindTerrainTextures(_groundMaterial);
            _terrainMask = GroundMesh.BuildTerrainMask(battle.PlayedMap);
            _groundMaterial.SetTexture("_TerrainMask", _terrainMask);
            _overlayTexture = new Texture2D(_map.Columns, _map.Rows, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            _overlayPixels = new Color32[_map.Columns * _map.Rows];
            Array.Fill(_overlayPixels, OverlayPainter.Clear);
            _overlayTexture.SetPixels32(_overlayPixels);
            _overlayTexture.Apply(false, false);
            _groundMaterial.SetTexture("_Overlay", _overlayTexture);
            _groundMaterial.SetVector(
                "_HeightRange",
                new Vector4(minH, Mathf.Max(maxH, minH + 1), 0, 0)
            );
            _ground = new GameObject("Planning ground");
            _ground.AddComponent<MeshFilter>().sharedMesh = _mesh;
            _ground.AddComponent<MeshRenderer>().sharedMaterial = _groundMaterial;
            _ground.AddComponent<MeshCollider>().sharedMesh = _mesh;
            _fields = new FieldUpload(_map.Columns, _map.Rows);
            _fieldCells = new uint[_map.Columns * _map.Rows * FieldUpload.Stride];
            _fields.Bind(_groundMaterial);
            _waterMaterial = new Material(_waterShader);
            _waterMaterial.SetFloat(
                "_DryDepthUm",
                _rules.Fields.Water != null ? _rules.Fields.Water.DryDepthUm : 5000
            );
            _fields.Bind(_waterMaterial);
            _water = new GameObject("Planning water");
            _water.AddComponent<MeshFilter>().sharedMesh = _mesh;
            _water.AddComponent<MeshRenderer>().sharedMaterial = _waterMaterial;

            Shader resolvedSkirt =
                _skirtShader != null ? _skirtShader : Shader.Find("GodGame/MapSkirt");
            if (resolvedSkirt != null)
            {
                _skirtMesh = GroundMesh.BuildSkirt(_terrain, step, minH);
                _skirtMaterial = new Material(resolvedSkirt);
                _skirt = new GameObject("Planning skirt");
                _skirt.AddComponent<MeshFilter>().sharedMesh = _skirtMesh;
                var skirtRenderer = _skirt.AddComponent<MeshRenderer>();
                skirtRenderer.sharedMaterial = _skirtMaterial;
                skirtRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            _deckRenderer = new DeckRenderer(
                battle.PlayedMap,
                _deckShader != null ? _deckShader : Shader.Find("GodGame/DebugDeck"),
                _woodenBridgeMesh,
                _footbridgeMesh
            );
            _worldMarkers = new WorldMarkerRenderer(
                battle.PlayedMap,
                _markerShader != null ? _markerShader : Shader.Find("GodGame/DebugMarkers"),
                new WorldMarkerMeshes(
                    _wreckMesh,
                    _treeMesh,
                    _felledTrunkMesh,
                    _fireMesh,
                    _boulderMesh,
                    _hedgerowMesh,
                    _wallDrystoneMesh,
                    _herdPenMesh
                ),
                _rainShader,
                _shadowShader,
                _bannerShader
            );
            _structures = new StructureSnapshot();
            _regiments = new RegimentSnapshot();
            _blockers = new BlockerSnapshot();
            _strikes = new StrikeSnapshot();
            _herds = new HerdSnapshot();
            _scrubHerds = new HerdSnapshot();

            BuildZoneLines();
            _cursorPreviewCircle = NewLine(
                "Cursor power preview",
                new Color(0.4f, 0.85f, 1f, 0.85f),
                1.4f,
                loop: true
            );
            _cursorPreviewCircle.gameObject.SetActive(false);

            _rubberBandLine = NewLine(
                "Line tool preview",
                new Color(0.95f, 0.82f, 0.35f, 0.92f),
                1.8f,
                loop: false
            );
            _rubberBandLine.positionCount = 2;
            _rubberBandLine.gameObject.SetActive(false);

            ResetReaders(battle);
            RefreshRoutePreview(battle);
        }

        private void BuildZoneLines()
        {
            DestroyLine(ref _objectiveLine);
            DestroyLine(ref _defenderZoneLine);

            if (
                _level != null
                && _level.Outcome.Variant == LevelOutcomeVariant.Objective
                && _level.Outcome.ObjectivePointCount >= 3
            )
            {
                _objectiveLine = NewLine(
                    "Objective Zone",
                    new Color(1f, 0.85f, 0.2f, 0.9f),
                    2.0f,
                    loop: true
                );
                int ptCount = _level.Outcome.ObjectivePointCount;
                _objectiveLine.positionCount = ptCount;
                for (int i = 0; i < ptCount; i++)
                {
                    int xMm = _level.Outcome.ObjectivePolygonMm[i * 2];
                    int yMm = _level.Outcome.ObjectivePolygonMm[i * 2 + 1];
                    _objectiveLine.SetPosition(i, GroundPoint(xMm / 1000f, yMm / 1000f, 1.8f));
                }
            }

            for (int z = 0; z < _map.DeploymentZones.Count; z++)
            {
                if (_map.DeploymentZones[z].Side == Side.Defender)
                {
                    RectMm r = _map.DeploymentZones[z].Area;
                    _defenderZoneLine = NewLine(
                        "Defender Deployment Zone",
                        new Color(0.32f, 0.68f, 1f, 0.72f),
                        1.5f,
                        loop: true
                    );
                    _defenderZoneLine.positionCount = 4;
                    _defenderZoneLine.SetPosition(
                        0,
                        GroundPoint(r.MinX / 1000f, r.MinY / 1000f, 1.4f)
                    );
                    _defenderZoneLine.SetPosition(
                        1,
                        GroundPoint(r.MaxX / 1000f, r.MinY / 1000f, 1.4f)
                    );
                    _defenderZoneLine.SetPosition(
                        2,
                        GroundPoint(r.MaxX / 1000f, r.MaxY / 1000f, 1.4f)
                    );
                    _defenderZoneLine.SetPosition(
                        3,
                        GroundPoint(r.MinX / 1000f, r.MaxY / 1000f, 1.4f)
                    );
                    _defenderZoneLine.gameObject.SetActive(false);
                    break;
                }
            }
        }

        private void RebuildMapPresentationIfNeeded(Battle battle)
        {
            if (battle.PlayedMap.Hash == _activePlayedMapHash)
            {
                return;
            }
            _activePlayedMapHash = battle.PlayedMap.Hash;
            _terrain = new Terrain(battle.PlayedMap);
            int step = _terrain.CellCount > 200_000 ? 2 : 1;
            var nextMesh = GroundMesh.Build(_terrain, step, out float minH, out float maxH);
            if (_ground != null)
            {
                _ground.GetComponent<MeshFilter>().sharedMesh = nextMesh;
                _ground.GetComponent<MeshCollider>().sharedMesh = nextMesh;
            }
            if (_water != null)
            {
                _water.GetComponent<MeshFilter>().sharedMesh = nextMesh;
            }
            if (_mesh != null)
            {
                Destroy(_mesh);
            }
            _mesh = nextMesh;
            if (_groundMaterial != null)
            {
                _groundMaterial.SetVector(
                    "_HeightRange",
                    new Vector4(minH, Mathf.Max(maxH, minH + 1), 0, 0)
                );
            }
            if (_skirt != null)
            {
                var nextSkirt = GroundMesh.BuildSkirt(_terrain, step, minH);
                _skirt.GetComponent<MeshFilter>().sharedMesh = nextSkirt;
                if (_skirtMesh != null)
                {
                    Destroy(_skirtMesh);
                }
                _skirtMesh = nextSkirt;
            }
            _deckRenderer?.Dispose();
            _deckRenderer = new DeckRenderer(
                battle.PlayedMap,
                _deckShader != null ? _deckShader : Shader.Find("GodGame/DebugDeck"),
                _woodenBridgeMesh,
                _footbridgeMesh
            );
            _worldMarkers?.Dispose();
            _worldMarkers = new WorldMarkerRenderer(
                battle.PlayedMap,
                _markerShader != null ? _markerShader : Shader.Find("GodGame/DebugMarkers"),
                new WorldMarkerMeshes(
                    _wreckMesh,
                    _treeMesh,
                    _felledTrunkMesh,
                    _fireMesh,
                    _boulderMesh,
                    _hedgerowMesh,
                    _wallDrystoneMesh,
                    _herdPenMesh
                ),
                _rainShader,
                _shadowShader,
                _bannerShader
            );
            BuildZoneLines();
            _overlayDirty = true;
        }

        private void ResetReaders(Battle battle)
        {
            RebuildMapPresentationIfNeeded(battle);
            var reader = new TrackReader(battle);
            _units?.Dispose();
            _units = new UnitCapsuleRenderer(
                _unitShader,
                reader.Capacity,
                _rules,
                reader.RegimentSides,
                _map,
                null,
                _unitMeshes,
                _unitVats,
                _unitMeshesLod2,
                _shadowShader
            );
            _reader = reader;
            if (_groundMaterial != null && battle.PlayedMap != null)
            {
                if (_terrainMask != null)
                {
                    Destroy(_terrainMask);
                }
                _terrainMask = GroundMesh.BuildTerrainMask(battle.PlayedMap);
                _groundMaterial.SetTexture("_TerrainMask", _terrainMask);
            }
        }

        private void RefreshRoutePreview(Battle battle)
        {
            if (battle.Plan.Hash == _routePlanHash)
            {
                return;
            }
            _routePlanHash = battle.Plan.Hash;

            var runner = new SerialRunner();
            var nav = new Navigation(battle.PlayedMap, _rules, runner);
            var systems = TickOrder.CreateDefault();
            systems[(int)TickStep.StructuresAndLoad] = new LoadSystem(_rules, nav);
            systems[(int)TickStep.RegimentAi] = new RegimentOrderSystem(_rules, nav, battle.Plan);
            systems[(int)TickStep.Navigation] = new NavigationSystem(nav);
            var sim = new Simulation(
                BattleSetup.Deploy(battle.PlayedMap, battle.Plan, _rules),
                battle.Seed,
                runner,
                systems,
                battle.Id
            );
            sim.Step();
            var routes = RoutePreview.AttackerRoutes(nav, sim.World);

            while (_routeLines.Count < routes.Length)
            {
                _routeLines.Add(
                    NewLine(
                        "Attacker Route Preview",
                        new Color(1f, 0.50f, 0.22f, 0.72f),
                        1.3f,
                        loop: false
                    )
                );
            }
            for (int i = 0; i < _routeLines.Count; i++)
            {
                bool hasRoute = i < routes.Length && routes[i] != null && routes[i].Count >= 2;
                _routeLines[i].gameObject.SetActive(hasRoute && _showRoutes && !_watchingBattle);
                if (!hasRoute)
                {
                    continue;
                }
                var pts = routes[i];
                _routeLines[i].positionCount = pts.Count;
                for (int k = 0; k < pts.Count; k++)
                {
                    float x = (float)pts[k].X.Raw / (1 << Fix.FractionalBits);
                    float z = (float)pts[k].Y.Raw / (1 << Fix.FractionalBits);
                    _routeLines[i].SetPosition(k, GroundPoint(x, z, 1.35f));
                }
            }
        }

        private void BuildUiShell()
        {
            if (_panelSettings == null)
            {
                return;
            }
            var document =
                gameObject.GetComponent<UIDocument>() ?? gameObject.AddComponent<UIDocument>();
            document.panelSettings = _panelSettings;
            var root = document.rootVisualElement;
            root.Clear();

            Color slateBg = new Color(0.07f, 0.09f, 0.13f, 0.90f);
            Color goldBorder = new Color(0.80f, 0.64f, 0.34f, 0.58f);
            Color goldAccent = new Color(0.88f, 0.72f, 0.38f, 1f);
            Color creamText = new Color(0.95f, 0.93f, 0.87f, 1f);
            Color mutedText = new Color(0.72f, 0.76f, 0.82f, 1f);

            // Top tactical header bar.
            _topBar = new VisualElement();
            _topBar.style.position = Position.Absolute;
            _topBar.style.left = 14;
            _topBar.style.top = 12;
            _topBar.style.flexDirection = FlexDirection.Row;
            _topBar.style.alignItems = Align.Center;
            StyleCard(_topBar, slateBg, goldBorder, 6, 10, 6);
            _topBar.style.borderLeftWidth = 3;
            _topBar.style.borderLeftColor = goldAccent;

            _levelsButton = MakeChipButton(
                "[Esc] Levels",
                () =>
                {
                    RefreshLevelSelect();
                    _levelSelect?.Toggle();
                }
            );
            _levelsButton.style.marginRight = 10;
            _topBar.Add(_levelsButton);

            _titleLabel = new Label();
            _titleLabel.style.color = creamText;
            _titleLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            _titleLabel.style.fontSize = 14;
            _titleLabel.style.marginRight = 14;
            _topBar.Add(_titleLabel);

            _clockLabel = new Label();
            _clockLabel.style.color = goldAccent;
            _clockLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            _clockLabel.style.fontSize = 13;
            _clockLabel.style.marginRight = 12;
            _topBar.Add(_clockLabel);

            _fillLabel = new Label();
            _fillLabel.style.color = mutedText;
            _fillLabel.style.fontSize = 12;
            _fillLabel.style.marginRight = 12;
            _topBar.Add(_fillLabel);

            _outcomeBadge = new Label();
            _outcomeBadge.style.color = Color.white;
            _outcomeBadge.style.unityFontStyleAndWeight = FontStyle.Bold;
            _outcomeBadge.style.fontSize = 12;
            _outcomeBadge.style.paddingLeft = 8;
            _outcomeBadge.style.paddingRight = 8;
            _outcomeBadge.style.paddingTop = 2;
            _outcomeBadge.style.paddingBottom = 2;
            _outcomeBadge.style.borderTopLeftRadius = 4;
            _outcomeBadge.style.borderTopRightRadius = 4;
            _outcomeBadge.style.borderBottomLeftRadius = 4;
            _outcomeBadge.style.borderBottomRightRadius = 4;
            _outcomeBadge.style.marginRight = 10;
            _outcomeBadge.style.display = DisplayStyle.None;
            _topBar.Add(_outcomeBadge);

            _fpsLabel = new Label();
            _fpsLabel.style.color = mutedText;
            _fpsLabel.style.fontSize = 11;
            _topBar.Add(_fpsLabel);
            root.Add(_topBar);

            // Fizzle / refusal alert banner.
            _warningBanner = new Label();
            _warningBanner.style.position = Position.Absolute;
            _warningBanner.style.left = 14;
            _warningBanner.style.top = 54;
            _warningBanner.style.maxWidth = 640;
            _warningBanner.style.whiteSpace = WhiteSpace.Normal;
            _warningBanner.style.color = new Color(1f, 0.88f, 0.86f, 1f);
            _warningBanner.style.fontSize = 12;
            StyleCard(
                _warningBanner,
                new Color(0.42f, 0.08f, 0.08f, 0.92f),
                new Color(0.95f, 0.30f, 0.25f, 0.85f),
                5,
                10,
                5
            );
            _warningBanner.style.display = DisplayStyle.None;
            root.Add(_warningBanner);

            // Causality trace card.
            _tracePanel = new Label();
            _tracePanel.style.position = Position.Absolute;
            _tracePanel.style.left = 14;
            _tracePanel.style.top = 60;
            _tracePanel.style.maxWidth = 540;
            _tracePanel.style.whiteSpace = WhiteSpace.Normal;
            _tracePanel.style.color = creamText;
            _tracePanel.style.fontSize = 12;
            StyleCard(_tracePanel, slateBg, goldBorder, 6, 12, 8);
            _tracePanel.style.borderLeftWidth = 3;
            _tracePanel.style.borderLeftColor = goldAccent;
            _tracePanel.style.display = DisplayStyle.None;
            root.Add(_tracePanel);

            // Right-side Campaign Objective, Briefing, Hint & 3-Star Side Quests HUD card.
            _objectiveCard = new VisualElement { name = "objective-hud-card" };
            _objectiveCard.style.position = Position.Absolute;
            _objectiveCard.style.right = 14;
            _objectiveCard.style.top = 12;
            _objectiveCard.style.width = 340;
            StyleCard(_objectiveCard, slateBg, goldBorder, 6, 12, 8);
            _objectiveCard.style.borderRightWidth = 3;
            _objectiveCard.style.borderRightColor = goldAccent;

            var objTopRow = new VisualElement();
            objTopRow.style.flexDirection = FlexDirection.Row;
            objTopRow.style.justifyContent = Justify.SpaceBetween;
            objTopRow.style.alignItems = Align.Center;

            _objectiveHeader = new Label("OBJECTIVES");
            _objectiveHeader.style.fontSize = 12;
            _objectiveHeader.style.unityFontStyleAndWeight = FontStyle.Bold;
            _objectiveHeader.style.color = goldAccent;
            objTopRow.Add(_objectiveHeader);

            _hintButton = MakeChipButton("[H] Hint", () => _showHint = !_showHint);
            objTopRow.Add(_hintButton);
            _objectiveCard.Add(objTopRow);

            _briefingLabel = new Label();
            _briefingLabel.style.fontSize = 11;
            _briefingLabel.style.color = creamText;
            _briefingLabel.style.whiteSpace = WhiteSpace.Normal;
            _briefingLabel.style.marginTop = 4;
            _objectiveCard.Add(_briefingLabel);

            _hintLabel = new Label();
            _hintLabel.style.fontSize = 11;
            _hintLabel.style.color = new Color(0.72f, 0.88f, 1f, 1f);
            _hintLabel.style.whiteSpace = WhiteSpace.Normal;
            _hintLabel.style.marginTop = 4;
            _hintLabel.style.display = DisplayStyle.None;
            _objectiveCard.Add(_hintLabel);

            _questRowsBox = new VisualElement();
            _questRowsBox.style.marginTop = 6;
            _objectiveCard.Add(_questRowsBox);
            root.Add(_objectiveCard);

            // Selected Defender Regiment bar (above bottom dock when a defender regiment is selected).
            _regimentBar = new VisualElement { name = "regiment-orders-bar" };
            _regimentBar.style.position = Position.Absolute;
            _regimentBar.style.left = 16;
            _regimentBar.style.bottom = 124;
            _regimentBar.style.flexDirection = FlexDirection.Row;
            _regimentBar.style.alignItems = Align.Center;
            StyleCard(_regimentBar, slateBg, new Color(0.38f, 0.70f, 0.98f, 0.75f), 6, 10, 5);
            _regimentBar.style.display = DisplayStyle.None;

            _regimentInfoLabel = new Label();
            _regimentInfoLabel.style.fontSize = 11;
            _regimentInfoLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            _regimentInfoLabel.style.color = new Color(0.78f, 0.90f, 1f, 1f);
            _regimentInfoLabel.style.marginRight = 8;
            _regimentBar.Add(_regimentInfoLabel);

            _orderToggleButton = MakeChipButton("[O] Open Order", ToggleSelectedRegimentOrder);
            _regimentBar.Add(_orderToggleButton);
            _regimentBar.Add(MakeChipButton("[,] -45°", () => RotateSelection(-4500)));
            _regimentBar.Add(MakeChipButton("[.] +45°", () => RotateSelection(4500)));

            _ditchButton = MakeChipButton("[D] Draw Ditch", StartSpademenDitch);
            _regimentBar.Add(_ditchButton);
            _clearDitchButton = MakeChipButton("Clear Ditch", ClearSpademenDitch);
            _regimentBar.Add(_clearDitchButton);
            root.Add(_regimentBar);

            // Bottom tactical command dock.
            _bottomDock = new VisualElement();
            _bottomDock.style.position = Position.Absolute;
            _bottomDock.style.left = 16;
            _bottomDock.style.right = 16;
            _bottomDock.style.bottom = 50;
            _bottomDock.style.flexDirection = FlexDirection.Row;
            _bottomDock.style.justifyContent = Justify.SpaceBetween;
            _bottomDock.style.alignItems = Align.FlexEnd;

            var leftToolsWrap = new VisualElement();
            leftToolsWrap.style.flexDirection = FlexDirection.Row;
            leftToolsWrap.style.alignItems = Align.Center;
            leftToolsWrap.style.flexShrink = 1;
            leftToolsWrap.style.maxWidth = new Length(56, LengthUnit.Percent);
            leftToolsWrap.style.marginRight = 10;
            StyleCard(leftToolsWrap, slateBg, goldBorder, 6, 6, 4);

            _toolRow = new VisualElement();
            _toolRow.style.flexDirection = FlexDirection.Row;
            _toolRow.style.flexWrap = Wrap.Wrap;
            _toolRow.style.flexShrink = 1;
            _toolRow.style.alignItems = Align.Center;
            leftToolsWrap.Add(_toolRow);

            _radiusControls = new VisualElement();
            _radiusControls.style.flexDirection = FlexDirection.Row;
            _radiusControls.style.alignItems = Align.Center;
            var radMinus = MakeChipButton("-", () => ChangeRadius(-10_000));
            radMinus.style.marginLeft = 6;
            radMinus.style.paddingLeft = 6;
            radMinus.style.paddingRight = 6;
            _radiusControls.Add(radMinus);

            _radiusChip = new Label("50m");
            _radiusChip.style.color = goldAccent;
            _radiusChip.style.fontSize = 11;
            _radiusChip.style.unityFontStyleAndWeight = FontStyle.Bold;
            _radiusChip.style.marginLeft = 3;
            _radiusChip.style.marginRight = 3;
            _radiusControls.Add(_radiusChip);

            var radPlus = MakeChipButton("+", () => ChangeRadius(10_000));
            radPlus.style.paddingLeft = 6;
            radPlus.style.paddingRight = 6;
            _radiusControls.Add(radPlus);
            leftToolsWrap.Add(_radiusControls);
            _bottomDock.Add(leftToolsWrap);

            var controlRow = new VisualElement();
            controlRow.style.flexDirection = FlexDirection.Row;
            controlRow.style.alignItems = Align.Center;
            StyleCard(controlRow, slateBg, goldBorder, 6, 6, 4);

            _commitWatchButton = MakeChipButton("[Enter] Commit & Watch", ToggleWatchBattle);
            _commitWatchButton.style.unityFontStyleAndWeight = FontStyle.Bold;
            controlRow.Add(_commitWatchButton);

            _playButton = MakeChipButton("[Space] Play", () => _playing = !_playing);
            controlRow.Add(_playButton);
            _speed1Button = MakeChipButton("1×", () => _playSpeed = 1f);
            _speed2Button = MakeChipButton("2×", () => _playSpeed = 2f);
            _speed4Button = MakeChipButton("4×", () => _playSpeed = 4f);
            controlRow.Add(_speed1Button);
            controlRow.Add(_speed2Button);
            controlRow.Add(_speed4Button);

            _routesButton = MakeChipButton("[P] Routes", () => _showRoutes = !_showRoutes);
            controlRow.Add(_routesButton);
            _ghostButton = MakeChipButton("[G] Ghost", () => _showGhost = !_showGhost);
            controlRow.Add(_ghostButton);
            _strainButton = MakeChipButton(
                "[T] Strain",
                () =>
                {
                    _showStrainOverlay = !_showStrainOverlay;
                    _overlayDirty = true;
                }
            );
            controlRow.Add(_strainButton);
            _moraleButton = MakeChipButton(
                "[M] Morale",
                () => _boostMoraleTints = !_boostMoraleTints
            );
            controlRow.Add(_moraleButton);
            controlRow.Add(MakeChipButton("[Tab] Results", () => _results?.Toggle()));
            controlRow.Add(MakeChipButton("[R] Reset", ResetPlan));

            _bottomDock.Add(controlRow);
            root.Add(_bottomDock);

            // Timeline scrubber bar.
            _bar = new VisualElement();
            _bar.style.position = Position.Absolute;
            _bar.style.left = 16;
            _bar.style.right = 16;
            _bar.style.bottom = 14;
            _bar.style.height = 30;
            StyleCard(_bar, slateBg, goldBorder, 6, 0, 0);

            _filled = new VisualElement();
            _filled.style.position = Position.Absolute;
            _filled.style.left = 0;
            _filled.style.top = 0;
            _filled.style.bottom = 0;
            _filled.style.backgroundColor = new Color(0.24f, 0.48f, 0.78f, 0.42f);
            _filled.style.borderTopLeftRadius = 5;
            _filled.style.borderBottomLeftRadius = 5;
            _bar.Add(_filled);

            _cursor = new VisualElement();
            _cursor.style.position = Position.Absolute;
            _cursor.style.top = -4;
            _cursor.style.bottom = -4;
            _cursor.style.width = 3;
            _cursor.style.backgroundColor = goldAccent;
            _cursor.pickingMode = PickingMode.Ignore;

            var cursorCap = new VisualElement();
            cursorCap.style.position = Position.Absolute;
            cursorCap.style.left = -4;
            cursorCap.style.top = -3;
            cursorCap.style.width = 11;
            cursorCap.style.height = 7;
            cursorCap.style.backgroundColor = new Color(1f, 0.92f, 0.65f, 1f);
            cursorCap.style.borderTopLeftRadius = 3;
            cursorCap.style.borderTopRightRadius = 3;
            cursorCap.style.borderBottomLeftRadius = 3;
            cursorCap.style.borderBottomRightRadius = 3;
            cursorCap.pickingMode = PickingMode.Ignore;
            _cursor.Add(cursorCap);
            _bar.Add(_cursor);

            _bar.RegisterCallback<PointerDownEvent>(e =>
            {
                _scrubbing = true;
                _bar.CapturePointer(e.pointerId);
                Scrub(e.localPosition.x);
            });
            _bar.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (_dragMarker != null)
                {
                    MoveCastMarker(e.localPosition.x);
                }
                else if (_scrubbing)
                {
                    Scrub(e.localPosition.x);
                }
            });
            _bar.RegisterCallback<PointerUpEvent>(e =>
            {
                if (_dragMarker != null)
                {
                    CommitEdit();
                }
                _dragMarker = null;
                _scrubbing = false;
                _bar.ReleasePointer(e.pointerId);
            });
            root.Add(_bar);

            _results = new ResultsScreen(root);
            _results.OnEditPlan += () =>
            {
                _watchingBattle = false;
                _playing = false;
            };
            _results.OnRetryLevel += ResetPlan;
            _results.OnNextLevel += AdvanceToNextCampaignLevel;
            _results.OnLevelSelect += () =>
            {
                _watchingBattle = false;
                _playing = false;
                RefreshLevelSelect();
                _levelSelect?.Show();
            };

            _levelSelect = new LevelSelectScreen(root);
            _levelSelect.OnSelectCampaignLevel += SwitchToCampaignLevel;
            _levelSelect.OnSelectSandbox += SwitchToSandbox;
        }

        private void RebuildDynamicTools()
        {
            if (_toolRow == null)
            {
                return;
            }
            _toolRow.Clear();
            _toolSlots.Clear();

            int key = 1;
            AddToolSlot(ToolMode.Move, "army", key++);

            if (_level != null)
            {
                for (int h = 0; h < _level.Hand.Count; h++)
                {
                    AddToolSlot(ToolMode.Power, _level.Hand[h].PowerId, key <= 9 ? key++ : 0);
                }
                for (int p = 0; p < _level.AllowedPieces.Count; p++)
                {
                    AddToolSlot(ToolMode.Piece, _level.AllowedPieces[p], key <= 9 ? key++ : 0);
                }
            }
            else
            {
                for (int i = 0; i < SandboxPowers.Length; i++)
                {
                    if (_rules.Power(SandboxPowers[i]) != null)
                    {
                        AddToolSlot(ToolMode.Power, SandboxPowers[i], key <= 9 ? key++ : 0);
                    }
                }
                for (int i = 0; i < SandboxPieces.Length; i++)
                {
                    AddToolSlot(ToolMode.Piece, SandboxPieces[i], key <= 9 ? key++ : 0);
                }
            }

            // Default to the first power in hand when available so new players can cast right away.
            if (_toolSlots.Count > 1 && _toolSlots[1].Mode == ToolMode.Power)
            {
                SelectToolSlot(_toolSlots[1]);
            }
            else if (_toolSlots.Count > 0)
            {
                SelectToolSlot(_toolSlots[0]);
            }
        }

        private void AddToolSlot(ToolMode mode, string id, int hotkey)
        {
            var slot = new ToolSlot
            {
                Mode = mode,
                Id = id,
                Hotkey = hotkey,
            };
            var btn = MakeChipButton(FormatSlotText(slot), () => SelectToolSlot(slot));
            slot.Button = btn;
            _toolSlots.Add(slot);
            _toolRow.Add(btn);
        }

        private void SelectToolSlot(ToolSlot slot)
        {
            if (slot == null)
            {
                return;
            }
            _linePieceStart = null;
            _ditchStart = null;
            _toolMode = slot.Mode;
            if (slot.Mode == ToolMode.Power)
            {
                _activePowerId = slot.Id;
                var p = _rules.Power(_activePowerId);
                if (p != null)
                {
                    _radiusMm = Mathf.Clamp(p.DefaultRadiusMm, p.MinRadiusMm, p.MaxRadiusMm);
                }
            }
            else if (slot.Mode == ToolMode.Piece)
            {
                _activePieceId = slot.Id;
            }
        }

        private string FormatSlotText(ToolSlot slot)
        {
            string prefix =
                slot.Hotkey > 0
                    ? "[" + slot.Hotkey.ToString(CultureInfo.InvariantCulture) + "] "
                    : "";
            if (slot.Mode == ToolMode.Move)
            {
                return prefix + "Army";
            }
            if (slot.Mode == ToolMode.Power)
            {
                string name = PrettyName(slot.Id);
                if (_level != null)
                {
                    int max = MaxChargesForPower(slot.Id);
                    int used = CountPlayerCasts(slot.Id);
                    int rem = Math.Max(0, max - used);
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "{0}{1} ({2}/{3})",
                        prefix,
                        name,
                        rem,
                        max
                    );
                }
                return prefix + name;
            }
            string pieceName = PrettyName(slot.Id);
            if (_level != null && TryGetPieceLimit(slot.Id, out int maxPieces))
            {
                int added = CountPlayerPieces(slot.Id);
                int rem = Math.Max(0, maxPieces - added);
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}{1} ({2}/{3})",
                    prefix,
                    pieceName,
                    rem,
                    maxPieces
                );
            }
            return prefix + pieceName;
        }

        private static string PrettyName(string id)
        {
            switch (id)
            {
                case "wind-shift":
                    return "Wind";
                case "drystone-wall":
                    return "Wall";
                case "wooden-bridge":
                    return "Bridge";
                case "footbridge":
                    return "Footbridge";
                case "hedgerow":
                    return "Hedge";
                default:
                    if (string.IsNullOrEmpty(id))
                    {
                        return "";
                    }
                    return char.ToUpperInvariant(id[0]) + id.Substring(1);
            }
        }

        private int MaxChargesForPower(string powerId)
        {
            if (_level == null)
            {
                return 99;
            }
            int total = 0;
            for (int i = 0; i < _level.Hand.Count; i++)
            {
                if (string.Equals(_level.Hand[i].PowerId, powerId, StringComparison.Ordinal))
                {
                    total += _level.Hand[i].Charges;
                }
            }
            return total;
        }

        private int CountPlayerCasts(string powerId)
        {
            int n = 0;
            for (int i = 0; i < _editor.Casts.Count; i++)
            {
                var c = _editor.Casts[i];
                if (
                    !_editor.IsDesignerCast(c.Id)
                    && string.Equals(c.Power, powerId, StringComparison.Ordinal)
                )
                {
                    n++;
                }
            }
            return n;
        }

        private bool TryGetPieceLimit(string pieceId, out int maxCount)
        {
            maxCount = 0;
            if (_level == null)
            {
                return false;
            }
            for (int i = 0; i < _level.PieceLimits.Count; i++)
            {
                if (string.Equals(_level.PieceLimits[i].PieceId, pieceId, StringComparison.Ordinal))
                {
                    maxCount = _level.PieceLimits[i].MaxCount;
                    return true;
                }
            }
            return false;
        }

        private int CountPlayerPieces(string pieceId)
        {
            int n = 0;
            for (int i = 0; i < _editor.Terrain.Count; i++)
            {
                var p = _editor.Terrain[i];
                if (
                    !_editor.IsDesignerPiece(p.Id)
                    && string.Equals(p.Kind, pieceId, StringComparison.Ordinal)
                )
                {
                    n++;
                }
            }
            return n;
        }

        private void RebuildTimelineNotches()
        {
            if (_bar == null || _worker == null)
            {
                return;
            }
            for (int i = 0; i < _tickMarks.Count; i++)
            {
                _tickMarks[i].RemoveFromHierarchy();
            }
            _tickMarks.Clear();

            int totalSec = Mathf.Max(30, Mathf.RoundToInt(EndSeconds));
            for (int sec = 30; sec < totalSec; sec += 30)
            {
                var tick = new VisualElement();
                tick.style.position = Position.Absolute;
                tick.style.top = 0;
                tick.style.bottom = 0;
                tick.style.width = 1;
                tick.style.backgroundColor = new Color(1f, 1f, 1f, 0.16f);
                tick.userData = sec / (float)totalSec;
                tick.pickingMode = PickingMode.Ignore;

                var lbl = new Label(CauseTrace.Clock(sec * SimConstants.TicksPerSecond));
                lbl.style.position = Position.Absolute;
                lbl.style.left = 4;
                lbl.style.top = 2;
                lbl.style.fontSize = 10;
                lbl.style.color = new Color(0.76f, 0.80f, 0.86f, 0.72f);
                lbl.pickingMode = PickingMode.Ignore;
                tick.Add(lbl);

                _bar.Insert(1, tick);
                _tickMarks.Add(tick);
            }
        }

        private void ToggleWatchBattle()
        {
            if (_watchingBattle)
            {
                _watchingBattle = false;
                _playing = false;
                return;
            }
            _watchingBattle = true;
            _linePieceStart = null;
            _ditchStart = null;
            _scrubSeconds = 0f;
            _playing = true;
            _resultsAutoShownForEdits = -1;
            _results?.Hide();
        }

        private void ToggleSelectedRegimentOrder()
        {
            var reg = FindSelectedDefenderRegiment();
            if (reg == null)
            {
                return;
            }
            reg.OpenOrder = !reg.OpenOrder;
            CommitEdit();
        }

        private void RotateSelection(int deltaCd)
        {
            if (_toolMode == ToolMode.Move)
            {
                var reg = FindSelectedDefenderRegiment();
                if (reg != null)
                {
                    reg.FacingCentiDegrees =
                        (((reg.FacingCentiDegrees + deltaCd) % 36_000) + 36_000) % 36_000;
                    CommitEdit();
                    return;
                }
            }
            if (!string.IsNullOrEmpty(_selectedCast) && !_editor.IsDesignerCast(_selectedCast))
            {
                var cast = _editor.Casts.Find(c => c.Id == _selectedCast);
                if (cast != null)
                {
                    cast.HeadingCd = (((cast.HeadingCd + deltaCd) % 36_000) + 36_000) % 36_000;
                    CommitEdit();
                }
            }
        }

        private void StartSpademenDitch()
        {
            var reg = FindSelectedDefenderRegiment();
            if (reg == null || reg.UnitType != "spademen")
            {
                return;
            }
            _toolMode = ToolMode.Ditch;
            _ditchStart = null;
            ShowNote("Click start and end points near your Spademen to stake a ditch.");
        }

        private void ClearSpademenDitch()
        {
            var reg = FindSelectedDefenderRegiment();
            if (reg == null || reg.DitchMm == null)
            {
                return;
            }
            reg.DitchMm = null;
            if (_toolMode == ToolMode.Ditch)
            {
                _toolMode = ToolMode.Move;
                _ditchStart = null;
            }
            CommitEdit();
        }

        private PlanEditor.Regiment FindSelectedDefenderRegiment()
        {
            if (string.IsNullOrEmpty(_selectedRegiment) || _editor == null)
            {
                return null;
            }
            var r = _editor.Army.Find(a => a.Id == _selectedRegiment);
            if (r == null)
            {
                return null;
            }
            if (_level != null && r.Side != "defender")
            {
                return null;
            }
            return r;
        }

        private void ShowNote(string message, float seconds = 3.5f)
        {
            _transientNote = message;
            _transientNoteUntil = Time.unscaledTime + seconds;
        }

        private static void StyleCard(
            VisualElement el,
            Color bg,
            Color border,
            float radius,
            float padX,
            float padY
        )
        {
            el.style.backgroundColor = bg;
            el.style.borderTopWidth = 1;
            el.style.borderBottomWidth = 1;
            el.style.borderLeftWidth = 1;
            el.style.borderRightWidth = 1;
            el.style.borderTopColor = border;
            el.style.borderBottomColor = border;
            el.style.borderLeftColor = border;
            el.style.borderRightColor = border;
            el.style.borderTopLeftRadius = radius;
            el.style.borderTopRightRadius = radius;
            el.style.borderBottomLeftRadius = radius;
            el.style.borderBottomRightRadius = radius;
            el.style.paddingLeft = padX;
            el.style.paddingRight = padX;
            el.style.paddingTop = padY;
            el.style.paddingBottom = padY;
        }

        private static Button MakeChipButton(string text, Action onClick)
        {
            var btn = new Button(onClick) { text = text };
            btn.style.marginLeft = 2;
            btn.style.marginRight = 2;
            btn.style.marginTop = 2;
            btn.style.marginBottom = 2;
            btn.style.paddingLeft = 7;
            btn.style.paddingRight = 7;
            btn.style.paddingTop = 3;
            btn.style.paddingBottom = 3;
            btn.style.fontSize = 11;
            btn.style.color = new Color(0.92f, 0.90f, 0.84f, 1f);
            btn.style.backgroundColor = new Color(0.14f, 0.18f, 0.24f, 0.90f);
            btn.style.borderTopWidth = 1;
            btn.style.borderBottomWidth = 1;
            btn.style.borderLeftWidth = 1;
            btn.style.borderRightWidth = 1;
            btn.style.borderTopColor = new Color(0.42f, 0.48f, 0.56f, 0.55f);
            btn.style.borderBottomColor = new Color(0.42f, 0.48f, 0.56f, 0.55f);
            btn.style.borderLeftColor = new Color(0.42f, 0.48f, 0.56f, 0.55f);
            btn.style.borderRightColor = new Color(0.42f, 0.48f, 0.56f, 0.55f);
            btn.style.borderTopLeftRadius = 4;
            btn.style.borderTopRightRadius = 4;
            btn.style.borderBottomLeftRadius = 4;
            btn.style.borderBottomRightRadius = 4;
            return btn;
        }

        private static void SetChipActive(Button btn, bool active)
        {
            if (btn == null)
            {
                return;
            }
            btn.style.backgroundColor = active
                ? new Color(0.38f, 0.29f, 0.12f, 0.95f)
                : new Color(0.14f, 0.18f, 0.24f, 0.90f);
            Color border = active
                ? new Color(0.94f, 0.78f, 0.38f, 1f)
                : new Color(0.42f, 0.48f, 0.56f, 0.55f);
            btn.style.borderTopColor = border;
            btn.style.borderBottomColor = border;
            btn.style.borderLeftColor = border;
            btn.style.borderRightColor = border;
            btn.style.color = active
                ? new Color(1f, 0.96f, 0.84f, 1f)
                : new Color(0.84f, 0.86f, 0.90f, 1f);
        }

        private float EndSeconds => _worker.EndTick / (float)SimConstants.TicksPerSecond;

        private void Scrub(float x)
        {
            float width = Mathf.Max(1, _bar.resolvedStyle.width);
            _scrubSeconds = Mathf.Clamp01(x / width) * EndSeconds;
        }

        private void MoveCastMarker(float x)
        {
            if (_watchingBattle || _editor.IsDesignerCast(_dragMarker))
            {
                return;
            }
            var cast = _editor.Casts.Find(c => c.Id == _dragMarker);
            if (cast == null)
            {
                return;
            }
            float width = Mathf.Max(1, _bar.resolvedStyle.width);
            cast.Tick = Mathf.Clamp(
                Mathf.RoundToInt(Mathf.Clamp01(x / width) * _worker.EndTick),
                0,
                _rules.LatestCastTick
            );
        }

        private void Update()
        {
            if (_worker == null)
            {
                return;
            }
            HandleInput();
            if (_playing)
            {
                _scrubSeconds = Mathf.Min(EndSeconds, _scrubSeconds + Time.deltaTime * _playSpeed);
                if (_scrubSeconds >= EndSeconds)
                {
                    _playing = false;
                }
            }

            // The worker moved to a new plan: its first published track; the old one becomes the ghost.
            var plan = _worker.Plan;
            if (!ReferenceEquals(plan, _shownPlan))
            {
                var nextBattle = new Battle(_rules, _map, plan, (ulong)_seed);
                if (_shownPlan != null)
                {
                    _ghostTrack = _fieldTrack;
                    _ghostReader = _reader;
                    if (_ghost == null)
                    {
                        _ghost = new UnitCapsuleRenderer(
                            _unitShader,
                            _reader.Capacity,
                            _rules,
                            _reader.RegimentSides,
                            _map,
                            new Color(0.6f, 0.6f, 0.6f),
                            _unitMeshes,
                            _unitVats
                        );
                    }
                    ResetReaders(nextBattle);
                }
                RefreshRoutePreview(nextBattle);
                _shownPlan = plan;
            }

            if (_defenderZoneLine != null)
            {
                _defenderZoneLine.gameObject.SetActive(
                    !_watchingBattle && (_toolMode == ToolMode.Move || _toolMode == ToolMode.Ditch)
                );
            }
            for (int i = 0; i < _routeLines.Count; i++)
            {
                bool hasPts = _routeLines[i].positionCount >= 2;
                _routeLines[i].gameObject.SetActive(hasPts && _showRoutes && !_watchingBattle);
            }

            var track = _worker.Track;
            int scrubTick = Mathf.RoundToInt(_scrubSeconds * SimConstants.TicksPerSecond);
            _worker.ReadBlockers(_blockers);
            _worker.ReadStrikes(_strikes);
            _worker.ReadHerds(_herds);
            var causes = _worker.ReadCauses();
            BuildScrubHerds(causes, scrubTick);
            _reader.ReadStructures(track, _scrubSeconds, _structures);
            _reader.ReadRegiments(track, _scrubSeconds, _regiments);
            float camDist = _camera != null ? _camera.Distance : 900f;
            _units.UpdateMoralePalette(_regiments, camDist, _boostMoraleTints, _scrubHerds);
            bool hasCurrent = _reader.Read(
                track,
                _scrubSeconds,
                out var previous,
                out var current,
                out float alpha
            );
            if (hasCurrent)
            {
                _units.Draw(previous, current, alpha, _reader, track, _scrubSeconds, camDist);
            }
            if (
                _showGhost
                && !_watchingBattle
                && _ghostReader != null
                && _ghost != null
                && _ghostReader.Read(
                    _ghostTrack,
                    _scrubSeconds,
                    out var gp,
                    out var gc,
                    out float ga
                )
            )
            {
                _ghost.Draw(gp, gc, ga, _ghostReader, _ghostTrack, _scrubSeconds, camDist);
            }

            MapData activeMap = _reader.Map ?? _map;
            Terrain activeTerrain = _reader.Terrain ?? _terrain;
            int fallTicks = _rules.Power("lightning")?.Lightning?.FallTicks ?? 40;
            _deckRenderer?.Draw(_structures, activeMap, _showStrainOverlay);
            SalvoAndBlockerProjection.CollectWrecks(
                _blockers,
                causes,
                activeMap,
                activeTerrain,
                scrubTick,
                filterByTime: true,
                includeCleared: false,
                _wreckInstances
            );
            SalvoAndBlockerProjection.CollectStoneLandings(
                causes,
                activeMap,
                activeTerrain,
                scrubTick,
                windowSeconds: 12f,
                _salvoInstances,
                _crushCountsScratch
            );
            SalvoAndBlockerProjection.CollectTrees(
                activeMap,
                activeTerrain,
                _strikes,
                causes,
                scrubTick,
                filterByTime: true,
                fallTicks,
                _treeInstances
            );
            SalvoAndBlockerProjection.CollectFelledTrees(
                _blockers,
                activeMap,
                activeTerrain,
                _strikes,
                causes,
                scrubTick,
                filterByTime: true,
                includeCleared: false,
                _felledTreeInstances
            );
            SalvoAndBlockerProjection.CollectFires(
                _blockers,
                activeMap,
                activeTerrain,
                _strikes,
                causes,
                scrubTick,
                filterByTime: true,
                includeExtinguished: false,
                _fireInstances
            );
            SalvoAndBlockerProjection.CollectLightningStrikes(
                _strikes,
                causes,
                activeMap,
                activeTerrain,
                scrubTick,
                windowSeconds: 1.5f,
                _strikeInstances
            );
            SalvoAndBlockerProjection.CollectHerdMarkers(
                _herds,
                hasCurrent ? current : null,
                activeMap,
                activeTerrain,
                causes,
                scrubTick,
                filterByTime: true,
                _herdInstances
            );
            _worldMarkers?.Draw(
                _wreckInstances,
                _salvoInstances,
                _treeInstances,
                _felledTreeInstances,
                _fireInstances,
                _strikeInstances,
                _herdInstances,
                Time.unscaledTime
            );
            SalvoAndBlockerProjection.CollectBoulders(activeMap, activeTerrain, _boulderInstances);
            SalvoAndBlockerProjection.CollectLineBarriers(
                plan,
                activeMap,
                activeTerrain,
                _barrierInstances
            );
            SalvoAndBlockerProjection.CollectHerdPens(activeMap, activeTerrain, _herdPenInstances);
            _worldMarkers?.DrawTerrainProps(
                _boulderInstances,
                _barrierInstances,
                _herdPenInstances,
                Time.unscaledTime
            );
            SalvoAndBlockerProjection.CollectActiveRainCasts(
                plan,
                causes,
                activeMap,
                activeTerrain,
                scrubTick,
                _rainInstances
            );
            _worldMarkers?.DrawRain(_rainInstances, Time.unscaledTime);
            SalvoAndBlockerProjection.CollectFlyingStones(
                causes,
                hasCurrent ? current : null,
                plan,
                activeMap,
                activeTerrain,
                scrubTick,
                _flyingStoneInstances
            );
            SalvoAndBlockerProjection.CollectArrowVolleys(
                plan,
                causes,
                hasCurrent ? current : null,
                activeMap,
                activeTerrain,
                scrubTick,
                _arrowInstances
            );
            _worldMarkers?.DrawProjectiles(
                _flyingStoneInstances,
                _arrowInstances,
                Time.unscaledTime
            );
            SalvoAndBlockerProjection.CollectRegimentBanners(
                hasCurrent ? current : null,
                _regiments,
                plan,
                activeMap,
                _bannerInstances
            );
            _worldMarkers?.DrawBanners(_bannerInstances, Time.unscaledTime);
            UploadFields(track);
            UpdateOverlay(track);
            DrawRings(track);
            DrawCasts();
            UpdateResults(track, plan);
            UpdateUi();
            Measure();
            Screenshot();
        }

        private void UpdateOverlay(PlaybackTrack track)
        {
            if (_overlayTexture == null || _overlayPixels == null)
            {
                return;
            }
            bool showLanding =
                (Keyboard.current != null && Keyboard.current.lKey.isPressed)
                || _dragMarker != null
                || _dragRegiment != null
                || _linePieceStart != null
                || _dragCastMode != DragCastMode.None;
            bool showStrain = _showStrainOverlay;
            int tickBucket = (int)(_scrubSeconds * SimConstants.TicksPerSecond) / 4;
            var spreads = showLanding ? _worker.ReadLandingSpreads() : Array.Empty<LandingSpread>();
            int causeCount = spreads.Length;
            if (
                !_overlayDirty
                && ReferenceEquals(track, _lastOverlayTrack)
                && tickBucket == _lastOverlayTick
                && causeCount == _lastOverlayCauses
                && showLanding == _lastOverlayLanding
                && showStrain == _lastOverlayStrain
            )
            {
                return;
            }
            Array.Fill(_overlayPixels, OverlayPainter.Clear);
            if (showStrain)
            {
                OverlayPainter.PaintStrain(_structures, _overlayPixels, clearFirst: false);
            }
            if (showLanding)
            {
                OverlayPainter.PaintLandingSpread(
                    spreads,
                    _map,
                    _rules.Launches.PreviewCellMm,
                    _overlayPixels,
                    clearFirst: false
                );
            }
            _overlayTexture.SetPixels32(_overlayPixels);
            _overlayTexture.Apply(false, false);
            _overlayDirty = false;
            _lastOverlayTrack = track;
            _lastOverlayTick = tickBucket;
            _lastOverlayCauses = causeCount;
            _lastOverlayLanding = showLanding;
            _lastOverlayStrain = showStrain;
        }

        private void UpdateResults(PlaybackTrack track, BattlePlan plan)
        {
            if (_results == null)
            {
                return;
            }
            var outcome = _worker.ReadOutcome();
            var causes = _worker.ReadCauses();
            var stars = _worker.ReadStars();
            var progress = _worker.ReadProgress();
            var status = outcome != null ? outcome.Kind : BattleOutcomeKind.Ongoing;
            if (
                !ReferenceEquals(track, _resultsTrack)
                || causes.Length != _resultsCausesCount
                || status != _resultsOutcomeStatus
            )
            {
                _results.HasNextLevel = NextCampaignIndex() >= 0;
                _results.SetData(outcome, causes, plan, _level, stars);
                if (_level != null && stars != null && stars.VictoryAchieved)
                {
                    LevelSelectScreen.SaveBestStars(_level.Id, stars.StarsEarned);
                }
                _resultsTrack = track;
                _resultsCausesCount = causes.Length;
                _resultsOutcomeStatus = status;
            }
            int scrubTick = (int)(_scrubSeconds * SimConstants.TicksPerSecond);
            int decidedTick =
                outcome != null && outcome.DecidedTick > 0
                    ? outcome.DecidedTick
                    : (outcome?.EvaluatedTick ?? int.MaxValue);
            bool finishedWatchAtEnd =
                _watchingBattle && progress.Complete && scrubTick >= _worker.EndTick - 1;
            if (
                (_playing || finishedWatchAtEnd)
                && _screenshotFile == null
                && _measureFile == null
                && outcome != null
                && (outcome.Kind != BattleOutcomeKind.Ongoing || finishedWatchAtEnd)
                && scrubTick >= decidedTick
                && _resultsAutoShownForEdits != progress.Edits
            )
            {
                _playing = false;
                _watchingBattle = false;
                _results.Show();
                _resultsAutoShownForEdits = progress.Edits;
            }
        }

        private void UploadFields(PlaybackTrack track)
        {
            int tick = (int)(_scrubSeconds * SimConstants.TicksPerSecond);
            int frameTick = tick / PlaybackTrack.FrameTicks * PlaybackTrack.FrameTicks;
            if (
                track == null
                || (
                    frameTick == _fieldTick
                    && ReferenceEquals(track, _fieldTrack)
                    && track.FrameCount * PlaybackTrack.FrameTicks > frameTick
                )
            )
            {
                if (_groundMaterial != null)
                {
                    bool speedHeld = Keyboard.current != null && Keyboard.current.vKey.isPressed;
                    _groundMaterial.SetFloat("_FieldMode", speedHeld ? 2 : 1);
                }
                return;
            }
            if (track.FieldsAt(tick, _fieldCells) >= 0)
            {
                _fields.Upload(_fieldCells);
                _fieldTick = frameTick;
            }
            _fieldTrack = track;
            bool speed = Keyboard.current != null && Keyboard.current.vKey.isPressed;
            _groundMaterial.SetFloat("_FieldMode", speed ? 2 : 1);
        }

        private void DrawRings(PlaybackTrack track)
        {
            bool show =
                _forceRings || (Keyboard.current != null && Keyboard.current.nKey.isPressed);
            var sample = track?.SampleAtOrBefore(
                (int)(_scrubSeconds * SimConstants.TicksPerSecond)
            );
            int regiments = _reader.RegimentSides.Length;
            while (_rings.Count < regiments)
            {
                _rings.Add(
                    NewLine("No-cast ring", new Color(0.9f, 0.2f, 0.2f, 0.8f), 1.2f, loop: true)
                );
            }
            for (int r = 0; r < _rings.Count; r++)
            {
                _rings[r].gameObject.SetActive(false);
            }
            if (
                !show
                || sample == null
                || !_reader.Read(track, _scrubSeconds, out _, out var current, out _)
            )
            {
                return;
            }
            var sumX = new float[regiments];
            var sumZ = new float[regiments];
            var n = new int[regiments];
            for (int u = 0; u < current.Count; u++)
            {
                if (current.Alive[u])
                {
                    int r = current.Regiment[u];
                    sumX[r] += current.X[u];
                    sumZ[r] += current.Z[u];
                    n[r]++;
                }
            }
            var spread = new float[regiments];
            for (int u = 0; u < current.Count; u++)
            {
                if (current.Alive[u])
                {
                    int r = current.Regiment[u];
                    float dx = current.X[u] - sumX[r] / n[r];
                    float dz = current.Z[u] - sumZ[r] / n[r];
                    spread[r] = Mathf.Max(spread[r], Mathf.Sqrt(dx * dx + dz * dz));
                }
            }
            for (int r = 0; r < regiments; r++)
            {
                if (n[r] == 0 || _reader.RegimentSides[r] == Side.Neutral)
                {
                    continue;
                }
                float range =
                    (_rules.Powers.Count > 0 ? _rules.Powers[0].RangeMm : 100_000) / 1000f;
                Circle(_rings[r], new Vector2(sumX[r] / n[r], sumZ[r] / n[r]), spread[r] + range);
                _rings[r].gameObject.SetActive(true);
            }
        }

        private bool IsWithinRangeAtScrub(float cx, float cz, float radiusM)
        {
            var track = _worker.Track;
            if (track == null || !_reader.Read(track, _scrubSeconds, out _, out var current, out _))
            {
                return false;
            }
            float limit = radiusM + 100f;
            float limitSq = limit * limit;
            for (int u = 0; u < current.Count; u++)
            {
                if (!current.Alive[u])
                {
                    continue;
                }
                int reg = current.Regiment[u];
                if (
                    reg >= 0
                    && reg < _reader.RegimentSides.Length
                    && _reader.RegimentSides[reg] == Side.Neutral
                )
                {
                    continue;
                }
                float dx = current.X[u] - cx;
                float dz = current.Z[u] - cz;
                if (dx * dx + dz * dz < limitSq)
                {
                    return true;
                }
            }
            return false;
        }

        private void DrawCasts()
        {
            var results = _worker.ReadCasts();
            while (_castCircles.Count < _editor.Casts.Count)
            {
                _castCircles.Add(NewLine("Cast area", Color.cyan, 1.5f, loop: true));
            }
            while (_castCones.Count < _editor.Casts.Count)
            {
                _castCones.Add(NewLine("Cast direction", Color.cyan, 1.4f, loop: false));
            }
            for (int i = 0; i < _castCircles.Count; i++)
            {
                bool used = i < _editor.Casts.Count;
                _castCircles[i].gameObject.SetActive(used);
                if (!used)
                {
                    _castCones[i].gameObject.SetActive(false);
                    continue;
                }
                var cast = _editor.Casts[i];
                bool red = Array.Exists(results, c => c.Id == cast.Id && c.Fizzled);
                var color = CastColor(cast, red);
                _castCircles[i].startColor = _castCircles[i].endColor = color;
                _castCircles[i].material.color = color;
                float cx = cast.XMm / 1000f;
                float cz = cast.YMm / 1000f;
                float r = cast.RadiusMm / 1000f;
                Circle(_castCircles[i], new Vector2(cx, cz), r);

                var power = _rules.Power(cast.Power);
                if (power?.WindShift != null)
                {
                    DrawWindPlumeLine(
                        _castCones[i],
                        cx,
                        cz,
                        r,
                        cast.HeadingCd,
                        power.WindShift,
                        color
                    );
                }
                else if (cast.Power == "lightning" && cast.HeadingCd != 0)
                {
                    DrawHeadingArrow(_castCones[i], cx, cz, r + 14f, cast.HeadingCd, color);
                }
                else
                {
                    _castCones[i].gameObject.SetActive(false);
                }
            }
        }

        private void DrawWindPlumeLine(
            LineRenderer line,
            float cx,
            float cz,
            float radiusM,
            int headingCd,
            WindShiftRules ws,
            Color color
        )
        {
            line.gameObject.SetActive(true);
            Color c = new Color(color.r, color.g, color.b, 0.72f);
            line.startColor = line.endColor = c;
            line.material.color = c;

            float rad = headingCd * 0.01f * Mathf.Deg2Rad;
            float ux = Mathf.Cos(rad);
            float uz = Mathf.Sin(rad);
            float vx = -uz;
            float vz = ux;
            float reach = ws.PlumeReachMm / 1000f;
            float halfW = radiusM + reach * Mathf.Tan(ws.PlumeHalfAngleCd * 0.01f * Mathf.Deg2Rad);

            float tipX = cx + ux * (radiusM + reach * 0.55f);
            float tipZ = cz + uz * (radiusM + reach * 0.55f);
            float endX = cx + ux * reach;
            float endZ = cz + uz * reach;

            line.positionCount = 8;
            line.SetPosition(0, GroundPoint(cx + vx * radiusM, cz + vz * radiusM, 1.8f));
            line.SetPosition(1, GroundPoint(endX + vx * halfW, endZ + vz * halfW, 1.8f));
            line.SetPosition(2, GroundPoint(endX - vx * halfW, endZ - vz * halfW, 1.8f));
            line.SetPosition(3, GroundPoint(cx - vx * radiusM, cz - vz * radiusM, 1.8f));
            line.SetPosition(4, GroundPoint(cx, cz, 1.9f));
            line.SetPosition(5, GroundPoint(tipX, tipZ, 1.9f));
            line.SetPosition(
                6,
                GroundPoint(tipX - ux * 10f + vx * 7f, tipZ - uz * 10f + vz * 7f, 1.9f)
            );
            line.SetPosition(
                7,
                GroundPoint(tipX - ux * 10f - vx * 7f, tipZ - uz * 10f - vz * 7f, 1.9f)
            );
        }

        private void DrawHeadingArrow(
            LineRenderer line,
            float cx,
            float cz,
            float lengthM,
            int headingCd,
            Color color
        )
        {
            line.gameObject.SetActive(true);
            line.startColor = line.endColor = color;
            line.material.color = color;
            float rad = headingCd * 0.01f * Mathf.Deg2Rad;
            float ux = Mathf.Cos(rad);
            float uz = Mathf.Sin(rad);
            float vx = -uz;
            float vz = ux;
            float tipX = cx + ux * lengthM;
            float tipZ = cz + uz * lengthM;
            line.positionCount = 5;
            line.SetPosition(0, GroundPoint(cx, cz, 1.9f));
            line.SetPosition(1, GroundPoint(tipX, tipZ, 1.9f));
            line.SetPosition(
                2,
                GroundPoint(tipX - ux * 6f + vx * 4f, tipZ - uz * 6f + vz * 4f, 1.9f)
            );
            line.SetPosition(3, GroundPoint(tipX, tipZ, 1.9f));
            line.SetPosition(
                4,
                GroundPoint(tipX - ux * 6f - vx * 4f, tipZ - uz * 6f - vz * 4f, 1.9f)
            );
        }

        private Vector3 GroundPoint(float x, float z, float liftM)
        {
            float cx = Mathf.Clamp(x, 0f, (_map.WidthMm - 1) / 1000f);
            float cz = Mathf.Clamp(z, 0f, (_map.DepthMm - 1) / 1000f);
            var p = new FixVec2(
                Fix.FromRatio((long)(cx * 1000), 1000),
                Fix.FromRatio((long)(cz * 1000), 1000)
            );
            return new Vector3(x, _terrain.HeightMmAt(p) / 1000f + liftM, z);
        }

        private LineRenderer NewLine(string name, Color color, float width, bool loop)
        {
            var line = new GameObject(name).AddComponent<LineRenderer>();
            line.loop = loop;
            line.positionCount = loop ? 64 : 2;
            line.widthMultiplier = width;
            line.material = new Material(_lineShader) { color = color };
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return line;
        }

        private void Circle(LineRenderer line, Vector2 centre, float radius)
        {
            if (line.positionCount != 64)
            {
                line.positionCount = 64;
            }
            for (int k = 0; k < line.positionCount; k++)
            {
                float a = k * Mathf.PI * 2 / line.positionCount;
                float x = centre.x + Mathf.Cos(a) * radius;
                float z = centre.y + Mathf.Sin(a) * radius;
                line.SetPosition(k, GroundPoint(x, z, 1.5f));
            }
        }

        private void UpdateUi()
        {
            if (_topBar == null)
            {
                return;
            }
            var progress = _worker.ReadProgress();
            var results = _worker.ReadCasts();
            var outcome = _worker.ReadOutcome();
            var stars = _worker.ReadStars();

            _titleLabel.text = _level != null ? _level.Title : ("Sandbox: " + _mapId);
            _clockLabel.text = string.Format(
                CultureInfo.InvariantCulture,
                "{0} / {1}",
                CauseTrace.Clock((int)(_scrubSeconds * SimConstants.TicksPerSecond)),
                CauseTrace.Clock(_worker.EndTick)
            );
            _fillLabel.text = progress.Complete
                ? string.Format(CultureInfo.InvariantCulture, "100% ({0:0} ms)", progress.FillMs)
                : string.Format(
                    CultureInfo.InvariantCulture,
                    "sim {0:0}%",
                    progress.Fraction * 100
                );

            if (outcome != null && outcome.Kind != BattleOutcomeKind.Ongoing)
            {
                bool win = outcome.Kind == BattleOutcomeKind.DefenderVictory;
                int t = outcome.DecidedTick > 0 ? outcome.DecidedTick : outcome.EvaluatedTick;
                string starSuffix =
                    win && stars != null
                        ? "  "
                            + new string('★', stars.StarsEarned)
                            + new string('☆', Math.Max(0, stars.MaxStars - stars.StarsEarned))
                        : "";
                _outcomeBadge.text = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} · {1} @ {2}{3}",
                    win ? "VICTORY" : "DEFEAT",
                    outcome.Reason,
                    CauseTrace.Clock(t),
                    starSuffix
                );
                _outcomeBadge.style.backgroundColor = win
                    ? new Color(0.11f, 0.56f, 0.30f, 0.95f)
                    : new Color(0.76f, 0.16f, 0.16f, 0.95f);
                _outcomeBadge.style.display = DisplayStyle.Flex;
            }
            else
            {
                _outcomeBadge.style.display = DisplayStyle.None;
            }

            _fpsLabel.text = string.Format(
                CultureInfo.InvariantCulture,
                "{0:0} fps",
                1f / Mathf.Max(0.0001f, Time.smoothDeltaTime)
            );

            var warnSb = new StringBuilder();
            foreach (var c in results)
            {
                if (c.Fizzled)
                {
                    if (warnSb.Length > 0)
                    {
                        warnSb.Append('\n');
                    }
                    int minDistM =
                        Math.Min(
                            c.Reasons.HasFlag(FizzleReasons.TooCloseToAttacker)
                                ? c.AttackerDistanceMm
                                : int.MaxValue,
                            c.Reasons.HasFlag(FizzleReasons.TooCloseToDefender)
                                ? c.DefenderDistanceMm
                                : int.MaxValue
                        ) / 1000;
                    warnSb
                        .Append("FIZZLED: ")
                        .Append(c.Id)
                        .Append(" at ")
                        .Append(CauseTrace.Clock(c.Tick))
                        .Append(": ")
                        .Append(c.Reasons)
                        .Append(" (")
                        .Append(minDistM)
                        .Append(" m from army — hold [N] for 100 m rings)");
                }
            }
            if (_editor.Error != null)
            {
                if (warnSb.Length > 0)
                {
                    warnSb.Append('\n');
                }
                warnSb.Append("REFUSED: ").Append(_editor.Error);
            }
            if (!string.IsNullOrEmpty(_transientNote) && Time.unscaledTime < _transientNoteUntil)
            {
                if (warnSb.Length > 0)
                {
                    warnSb.Append('\n');
                }
                warnSb.Append(_transientNote);
            }
            string warnings = warnSb.ToString();
            _warningBanner.text = warnings;
            bool hasWarnings = warnings.Length > 0;
            _warningBanner.style.display = hasWarnings ? DisplayStyle.Flex : DisplayStyle.None;

            _tracePanel.text = _trace;
            _tracePanel.style.top = hasWarnings ? 104 : 58;
            _tracePanel.style.display = string.IsNullOrEmpty(_trace)
                ? DisplayStyle.None
                : DisplayStyle.Flex;

            UpdateObjectiveCard(outcome, stars);
            UpdateRegimentBar();

            for (int i = 0; i < _toolSlots.Count; i++)
            {
                var slot = _toolSlots[i];
                slot.Button.text = FormatSlotText(slot);
                bool active =
                    !_watchingBattle
                    && (
                        (
                            slot.Mode == ToolMode.Move
                            && (_toolMode == ToolMode.Move || _toolMode == ToolMode.Ditch)
                        )
                        || (
                            slot.Mode == ToolMode.Power
                            && _toolMode == ToolMode.Power
                            && slot.Id == _activePowerId
                        )
                        || (
                            slot.Mode == ToolMode.Piece
                            && _toolMode == ToolMode.Piece
                            && slot.Id == _activePieceId
                        )
                    );
                SetChipActive(slot.Button, active);
            }

            bool showRadius = _toolMode == ToolMode.Power && !_watchingBattle;
            _radiusControls.style.display = showRadius ? DisplayStyle.Flex : DisplayStyle.None;
            if (_radiusChip != null)
            {
                _radiusChip.text = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}m",
                    _radiusMm / 1000
                );
            }

            if (_commitWatchButton != null)
            {
                _commitWatchButton.text = _watchingBattle
                    ? "[Enter] Back to Plan"
                    : "[Enter] Commit & Watch";
                SetChipActive(_commitWatchButton, _watchingBattle);
            }
            if (_playButton != null)
            {
                _playButton.text = _playing ? "[Space] Pause" : "[Space] Play";
                SetChipActive(_playButton, _playing);
            }
            SetChipActive(_speed1Button, Mathf.Approximately(_playSpeed, 1f));
            SetChipActive(_speed2Button, Mathf.Approximately(_playSpeed, 2f));
            SetChipActive(_speed4Button, Mathf.Approximately(_playSpeed, 4f));
            SetChipActive(_routesButton, _showRoutes);
            SetChipActive(_ghostButton, _showGhost);
            SetChipActive(_strainButton, _showStrainOverlay);
            SetChipActive(_moraleButton, _boostMoraleTints);

            float width = Mathf.Max(1, _bar.resolvedStyle.width);
            _filled.style.width = width * progress.Fraction;
            _cursor.style.left = width * Mathf.Clamp01(_scrubSeconds / EndSeconds) - 1;
            for (int i = 0; i < _tickMarks.Count; i++)
            {
                float frac = (float)_tickMarks[i].userData;
                _tickMarks[i].style.left = width * frac;
            }
            while (_markers.Count < _editor.Casts.Count)
            {
                var marker = new VisualElement();
                marker.style.position = Position.Absolute;
                marker.style.top = 4;
                marker.style.bottom = 4;
                marker.style.width = 10;
                marker.style.borderTopLeftRadius = 4;
                marker.style.borderTopRightRadius = 4;
                marker.style.borderBottomLeftRadius = 4;
                marker.style.borderBottomRightRadius = 4;
                marker.style.borderTopWidth = 1;
                marker.style.borderBottomWidth = 1;
                marker.style.borderLeftWidth = 1;
                marker.style.borderRightWidth = 1;
                marker.style.borderTopColor = new Color(1f, 1f, 1f, 0.85f);
                marker.style.borderBottomColor = new Color(1f, 1f, 1f, 0.85f);
                marker.style.borderLeftColor = new Color(1f, 1f, 1f, 0.85f);
                marker.style.borderRightColor = new Color(1f, 1f, 1f, 0.85f);
                marker.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (_watchingBattle)
                    {
                        return;
                    }
                    _dragMarker = (string)marker.userData;
                    _selectedCast = _dragMarker;
                    _bar.CapturePointer(e.pointerId);
                    e.StopPropagation();
                });
                _bar.Add(marker);
                _markers.Add(marker);
            }
            for (int i = 0; i < _markers.Count; i++)
            {
                bool used = i < _editor.Casts.Count;
                _markers[i].style.display = used ? DisplayStyle.Flex : DisplayStyle.None;
                if (!used)
                {
                    continue;
                }
                var cast = _editor.Casts[i];
                bool red = Array.Exists(results, c => c.Id == cast.Id && c.Fizzled);
                _markers[i].userData = cast.Id;
                _markers[i].style.left = width * cast.Tick / (float)_worker.EndTick - 5;
                _markers[i].style.backgroundColor = CastColor(cast, red);
                _markers[i].tooltip = red
                    ? cast.Id + ": fizzles (<100 m)"
                    : (cast.Id + " (" + cast.Power + ")");
            }
        }

        private void UpdateObjectiveCard(BattleOutcomeResult outcome, LevelStarSummary stars)
        {
            if (_objectiveCard == null)
            {
                return;
            }
            if (_level == null)
            {
                _objectiveHeader.text = "FREE SANDBOX";
                _briefingLabel.text =
                    "Shape terrain, cast Rain, Rot, Lightning, or Wind Shift (drag to aim gale), scrub the timeline, or right-click any regiment for its causality trace.";
                _hintButton.style.display = DisplayStyle.None;
                _hintLabel.style.display = DisplayStyle.None;
                _questRowsBox.Clear();
                return;
            }

            _objectiveHeader.text =
                _level.Outcome.Variant == LevelOutcomeVariant.Objective
                    ? "DEFEND THE OBJECTIVE"
                    : "HOLD UNTIL SUNSET";
            _briefingLabel.text = !string.IsNullOrEmpty(_level.Briefing)
                ? _level.Briefing
                : (
                    "Hold off the attacking army until "
                    + CauseTrace.Clock(_level.Outcome.SunsetTick)
                    + "."
                );

            bool hasHint = !string.IsNullOrEmpty(_level.Hint);
            _hintButton.style.display = hasHint ? DisplayStyle.Flex : DisplayStyle.None;
            SetChipActive(_hintButton, _showHint);
            _hintLabel.text = hasHint ? ("Hint: " + _level.Hint) : "";
            _hintLabel.style.display = hasHint && _showHint ? DisplayStyle.Flex : DisplayStyle.None;

            _questRowsBox.Clear();
            bool won = outcome != null && outcome.Kind == BattleOutcomeKind.DefenderVictory;
            _questRowsBox.Add(
                BuildHudQuestRow(
                    won,
                    "★ Win the battle ("
                        + (
                            _level.Outcome.Variant == LevelOutcomeVariant.Objective
                                ? "keep objective safe"
                                : "rout attackers or hold"
                        )
                        + ")"
                )
            );
            if (stars != null)
            {
                for (int i = 0; i < stars.Quests.Count; i++)
                {
                    var q = stars.Quests[i];
                    _questRowsBox.Add(BuildHudQuestRow(q.Completed, "★ " + q.Description));
                }
            }
        }

        private static Label BuildHudQuestRow(bool done, string text)
        {
            var lbl = new Label((done ? "[✓] " : "[ ] ") + text);
            lbl.style.fontSize = 11;
            lbl.style.whiteSpace = WhiteSpace.Normal;
            lbl.style.marginTop = 2;
            lbl.style.color = done
                ? new Color(0.56f, 0.94f, 0.66f, 1f)
                : new Color(0.80f, 0.84f, 0.90f, 1f);
            return lbl;
        }

        private void UpdateRegimentBar()
        {
            if (_regimentBar == null)
            {
                return;
            }
            var reg = FindSelectedDefenderRegiment();
            if (
                _watchingBattle
                || reg == null
                || (_toolMode != ToolMode.Move && _toolMode != ToolMode.Ditch)
            )
            {
                _regimentBar.style.display = DisplayStyle.None;
                return;
            }
            _regimentBar.style.display = DisplayStyle.Flex;
            _regimentInfoLabel.text = string.Format(
                CultureInfo.InvariantCulture,
                "{0} ({1} ×{2}, {3}°)",
                reg.Id,
                reg.UnitType,
                reg.Soldiers,
                reg.FacingCentiDegrees / 100
            );
            _orderToggleButton.text = reg.OpenOrder ? "[O] Open Order ✓" : "[O] Close Order";
            SetChipActive(_orderToggleButton, reg.OpenOrder);

            bool isSpademen = reg.UnitType == "spademen";
            _ditchButton.style.display = isSpademen ? DisplayStyle.Flex : DisplayStyle.None;
            SetChipActive(_ditchButton, _toolMode == ToolMode.Ditch);
            _clearDitchButton.style.display =
                isSpademen && reg.DitchMm != null && reg.DitchMm.Length >= 4
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;
        }

        private void HandleInput()
        {
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            if (keyboard == null || mouse == null)
            {
                return;
            }

            if (keyboard.escapeKey.wasPressedThisFrame)
            {
                if (_linePieceStart != null || _ditchStart != null)
                {
                    _linePieceStart = null;
                    _ditchStart = null;
                    if (_toolMode == ToolMode.Ditch)
                    {
                        _toolMode = ToolMode.Move;
                    }
                    return;
                }
                if (_results != null && _results.IsVisible)
                {
                    _results.Hide();
                    return;
                }
                if (_watchingBattle)
                {
                    _watchingBattle = false;
                    _playing = false;
                    return;
                }
                RefreshLevelSelect();
                _levelSelect?.Toggle();
                return;
            }

            if (_levelSelect != null && _levelSelect.IsVisible)
            {
                return;
            }

            if (keyboard.tabKey.wasPressedThisFrame)
            {
                _results?.Toggle();
            }
            if (_results != null && _results.IsVisible)
            {
                return;
            }

            if (
                keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame
            )
            {
                ToggleWatchBattle();
            }
            if (keyboard.spaceKey.wasPressedThisFrame)
            {
                _playing = !_playing;
            }
            if (keyboard.rKey.wasPressedThisFrame)
            {
                ResetPlan();
            }
            if (keyboard.pKey.wasPressedThisFrame)
            {
                _showRoutes = !_showRoutes;
            }
            if (keyboard.hKey.wasPressedThisFrame)
            {
                _showHint = !_showHint;
            }
            if (keyboard.gKey.wasPressedThisFrame)
            {
                _showGhost = !_showGhost;
            }
            if (keyboard.tKey.wasPressedThisFrame)
            {
                _showStrainOverlay = !_showStrainOverlay;
                _overlayDirty = true;
            }
            if (keyboard.mKey.wasPressedThisFrame)
            {
                _boostMoraleTints = !_boostMoraleTints;
            }
            if (keyboard.oKey.wasPressedThisFrame && !_watchingBattle)
            {
                ToggleSelectedRegimentOrder();
            }
            if (keyboard.dKey.wasPressedThisFrame && !_watchingBattle)
            {
                StartSpademenDitch();
            }
            if (keyboard.commaKey.wasPressedThisFrame && !_watchingBattle)
            {
                RotateSelection(-1500);
            }
            if (keyboard.periodKey.wasPressedThisFrame && !_watchingBattle)
            {
                RotateSelection(1500);
            }
            if (keyboard.leftBracketKey.wasPressedThisFrame && !_watchingBattle)
            {
                ChangeRadius(-10_000);
            }
            if (keyboard.rightBracketKey.wasPressedThisFrame && !_watchingBattle)
            {
                ChangeRadius(10_000);
            }

            if (!_watchingBattle)
            {
                CheckHotkey(keyboard.digit1Key, 1);
                CheckHotkey(keyboard.digit2Key, 2);
                CheckHotkey(keyboard.digit3Key, 3);
                CheckHotkey(keyboard.digit4Key, 4);
                CheckHotkey(keyboard.digit5Key, 5);
                CheckHotkey(keyboard.digit6Key, 6);
                CheckHotkey(keyboard.digit7Key, 7);
                CheckHotkey(keyboard.digit8Key, 8);
                CheckHotkey(keyboard.digit9Key, 9);

                if (
                    keyboard.deleteKey.wasPressedThisFrame
                    || keyboard.backspaceKey.wasPressedThisFrame
                )
                {
                    DeleteSelectedCastOrPiece();
                }
            }

            Vector2 panelMouse = new Vector2(
                mouse.position.ReadValue().x,
                Screen.height - mouse.position.ReadValue().y
            );
            bool overUi =
                (_bar != null && _bar.worldBound.Contains(panelMouse))
                || (_bottomDock != null && _bottomDock.worldBound.Contains(panelMouse))
                || (_topBar != null && _topBar.worldBound.Contains(panelMouse))
                || (_objectiveCard != null && _objectiveCard.worldBound.Contains(panelMouse))
                || (
                    _regimentBar != null
                    && _regimentBar.style.display == DisplayStyle.Flex
                    && _regimentBar.worldBound.Contains(panelMouse)
                );

            if (overUi || !PointOnMap(mouse.position.ReadValue(), out Vector3 point))
            {
                if (_cursorPreviewCircle != null)
                {
                    _cursorPreviewCircle.gameObject.SetActive(false);
                }
                if (_rubberBandLine != null)
                {
                    _rubberBandLine.gameObject.SetActive(false);
                }
                if (!mouse.leftButton.isPressed)
                {
                    _dragCastMode = DragCastMode.None;
                }
                return;
            }

            if (mouse.rightButton.wasPressedThisFrame)
            {
                if (_linePieceStart != null || _ditchStart != null)
                {
                    _linePieceStart = null;
                    _ditchStart = null;
                    if (_toolMode == ToolMode.Ditch)
                    {
                        _toolMode = ToolMode.Move;
                    }
                }
                else
                {
                    ShowTrace(point);
                }
            }

            if (_watchingBattle)
            {
                if (_cursorPreviewCircle != null)
                {
                    _cursorPreviewCircle.gameObject.SetActive(false);
                }
                if (_rubberBandLine != null)
                {
                    _rubberBandLine.gameObject.SetActive(false);
                }
                return;
            }

            int xMm = Mathf.RoundToInt(point.x * 1000);
            int yMm = Mathf.RoundToInt(point.z * 1000);

            UpdateLiveToolPreviews(point);

            switch (_toolMode)
            {
                case ToolMode.Move:
                    HandleArmyMove(mouse, point, xMm, yMm);
                    break;
                case ToolMode.Ditch:
                    HandleDitchPlacement(mouse, point, xMm, yMm);
                    break;
                case ToolMode.Power:
                    PlaceOrDragCast(mouse, xMm, yMm, _activePowerId);
                    break;
                case ToolMode.Piece:
                    PlaceTerrainPiece(mouse, point, xMm, yMm, _activePieceId);
                    break;
            }
        }

        private void CheckHotkey(UnityEngine.InputSystem.Controls.KeyControl key, int number)
        {
            if (key != null && key.wasPressedThisFrame)
            {
                for (int i = 0; i < _toolSlots.Count; i++)
                {
                    if (_toolSlots[i].Hotkey == number)
                    {
                        SelectToolSlot(_toolSlots[i]);
                        break;
                    }
                }
            }
        }

        private void DeleteSelectedCastOrPiece()
        {
            int removed = 0;
            if (!string.IsNullOrEmpty(_selectedCast))
            {
                if (_editor.IsDesignerCast(_selectedCast))
                {
                    ShowNote("Starting scenario casts cannot be deleted.");
                }
                else
                {
                    removed += _editor.Casts.RemoveAll(c => c.Id == _selectedCast);
                    _selectedCast = null;
                }
            }
            if (removed == 0 && !string.IsNullOrEmpty(_selectedPiece))
            {
                if (_editor.IsDesignerPiece(_selectedPiece))
                {
                    ShowNote("Starting map terrain pieces cannot be deleted.");
                }
                else
                {
                    removed += _editor.Terrain.RemoveAll(p => p.Id == _selectedPiece);
                    _selectedPiece = null;
                }
            }
            if (removed > 0)
            {
                CommitEdit();
            }
        }

        private void UpdateLiveToolPreviews(Vector3 point)
        {
            if (_cursorPreviewCircle != null)
            {
                bool showPowerRing =
                    _toolMode == ToolMode.Power && _dragCastMode == DragCastMode.None;
                _cursorPreviewCircle.gameObject.SetActive(showPowerRing);
                if (showPowerRing)
                {
                    var p = _rules.Power(_activePowerId);
                    int rMm =
                        p != null
                            ? Mathf.Clamp(_radiusMm, p.MinRadiusMm, p.MaxRadiusMm)
                            : _radiusMm;
                    float rM = rMm / 1000f;
                    bool tooClose = IsWithinRangeAtScrub(point.x, point.z, rM);
                    Color c = tooClose
                        ? new Color(0.96f, 0.22f, 0.22f, 0.90f)
                        : new Color(0.38f, 0.88f, 1f, 0.80f);
                    _cursorPreviewCircle.startColor = _cursorPreviewCircle.endColor = c;
                    _cursorPreviewCircle.material.color = c;
                    Circle(_cursorPreviewCircle, new Vector2(point.x, point.z), rM);
                }
            }

            if (_rubberBandLine != null)
            {
                Vector3? anchor = _toolMode == ToolMode.Ditch ? _ditchStart : _linePieceStart;
                bool showBand = anchor.HasValue;
                _rubberBandLine.gameObject.SetActive(showBand);
                if (showBand)
                {
                    _rubberBandLine.SetPosition(
                        0,
                        GroundPoint(anchor.Value.x, anchor.Value.z, 1.8f)
                    );
                    _rubberBandLine.SetPosition(1, GroundPoint(point.x, point.z, 1.8f));
                }
            }
        }

        private void HandleArmyMove(Mouse mouse, Vector3 point, int xMm, int yMm)
        {
            if (mouse.leftButton.wasPressedThisFrame)
            {
                string nearest = NearestRegiment(point);
                if (nearest == null)
                {
                    _selectedRegiment = null;
                    return;
                }
                var reg = _editor.Army.Find(a => a.Id == nearest);
                if (reg != null && _level != null && reg.Side != "defender")
                {
                    ShowNote(
                        "Enemy regiments follow their battle plan — deploy your Blue defenders inside your zone."
                    );
                    ShowTrace(point);
                    return;
                }
                _selectedRegiment = nearest;
                _dragRegiment = nearest;
                _dragRegStartXMm = reg?.XMm ?? xMm;
                _dragRegStartYMm = reg?.YMm ?? yMm;
            }
            else if (mouse.leftButton.isPressed && _dragRegiment != null)
            {
                var r = _editor.Army.Find(a => a.Id == _dragRegiment);
                if (r != null)
                {
                    r.XMm = xMm;
                    r.YMm = yMm;
                }
            }
            else if (mouse.leftButton.wasReleasedThisFrame && _dragRegiment != null)
            {
                var r = _editor.Army.Find(a => a.Id == _dragRegiment);
                _dragRegiment = null;
                if (r != null && (r.XMm != _dragRegStartXMm || r.YMm != _dragRegStartYMm))
                {
                    r.XMm = xMm;
                    r.YMm = yMm;
                    CommitEdit();
                }
            }
        }

        private void HandleDitchPlacement(Mouse mouse, Vector3 point, int xMm, int yMm)
        {
            if (!mouse.leftButton.wasPressedThisFrame)
            {
                return;
            }
            var reg = FindSelectedDefenderRegiment();
            if (reg == null || reg.UnitType != "spademen")
            {
                _toolMode = ToolMode.Move;
                _ditchStart = null;
                return;
            }
            if (_ditchStart == null)
            {
                _ditchStart = point;
            }
            else
            {
                reg.DitchMm = new[]
                {
                    Mathf.RoundToInt(_ditchStart.Value.x * 1000),
                    Mathf.RoundToInt(_ditchStart.Value.z * 1000),
                    xMm,
                    yMm,
                };
                _ditchStart = null;
                _toolMode = ToolMode.Move;
                CommitEdit();
            }
        }

        private void PlaceOrDragCast(Mouse mouse, int xMm, int yMm, string powerId)
        {
            if (mouse.leftButton.wasPressedThisFrame)
            {
                var hit = _editor.Casts.Find(c =>
                    (long)(c.XMm - xMm) * (c.XMm - xMm) + (long)(c.YMm - yMm) * (c.YMm - yMm)
                    < (long)c.RadiusMm * c.RadiusMm
                );
                if (hit != null)
                {
                    _selectedCast = hit.Id;
                    _selectedPiece = null;
                    if (_editor.IsDesignerCast(hit.Id))
                    {
                        ShowNote("Starting scenario casts are fixed.");
                        return;
                    }
                    _dragCastStartXMm = hit.XMm;
                    _dragCastStartYMm = hit.YMm;
                    _dragCastStartHeadingCd = hit.HeadingCd;
                    _dragCastMode = DragCastMode.MovePosition;
                    return;
                }

                var power = _rules.Power(powerId);
                if (power == null)
                {
                    return;
                }
                int radius = Mathf.Clamp(_radiusMm, power.MinRadiusMm, power.MaxRadiusMm);
                bool directional = power.WindShift != null || powerId == "lightning";
                var cast = new PlanEditor.Cast
                {
                    Id = _editor.NewId(powerId),
                    Power = powerId,
                    Tick = Mathf.Clamp(
                        Mathf.RoundToInt(_scrubSeconds * SimConstants.TicksPerSecond),
                        0,
                        _rules.LatestCastTick
                    ),
                    XMm = Mathf.Clamp(xMm, radius, _map.WidthMm - radius),
                    YMm = Mathf.Clamp(yMm, radius, _map.DepthMm - radius),
                    RadiusMm = radius,
                    HeadingCd = 0,
                };
                _editor.Casts.Add(cast);
                if (CommitEdit())
                {
                    _selectedCast = cast.Id;
                    _selectedPiece = null;
                    _dragCastStartXMm = cast.XMm;
                    _dragCastStartYMm = cast.YMm;
                    _dragCastStartHeadingCd = cast.HeadingCd;
                    _dragCastMode = directional
                        ? DragCastMode.AimHeading
                        : DragCastMode.MovePosition;
                    if (power.WindShift != null)
                    {
                        ShowNote("Drag to aim the gale direction (or use [,] and [.] to rotate).");
                    }
                }
            }
            else if (mouse.leftButton.isPressed && _dragCastMode != DragCastMode.None)
            {
                var selected = _editor.Casts.Find(c => c.Id == _selectedCast);
                if (selected == null)
                {
                    return;
                }
                if (_dragCastMode == DragCastMode.AimHeading)
                {
                    float dx = (xMm - selected.XMm) / 1000f;
                    float dz = (yMm - selected.YMm) / 1000f;
                    if (dx * dx + dz * dz > 16f)
                    {
                        int degCd = Mathf.RoundToInt(Mathf.Atan2(dz, dx) * Mathf.Rad2Deg * 100f);
                        selected.HeadingCd = ((degCd % 36_000) + 36_000) % 36_000;
                    }
                }
                else
                {
                    selected.XMm = Mathf.Clamp(
                        xMm,
                        selected.RadiusMm,
                        _map.WidthMm - selected.RadiusMm
                    );
                    selected.YMm = Mathf.Clamp(
                        yMm,
                        selected.RadiusMm,
                        _map.DepthMm - selected.RadiusMm
                    );
                }
            }
            else if (mouse.leftButton.wasReleasedThisFrame && _dragCastMode != DragCastMode.None)
            {
                var mode = _dragCastMode;
                _dragCastMode = DragCastMode.None;
                var selected = _editor.Casts.Find(c => c.Id == _selectedCast);
                if (selected == null)
                {
                    return;
                }
                bool changed =
                    mode == DragCastMode.AimHeading
                        ? selected.HeadingCd != _dragCastStartHeadingCd
                        : (selected.XMm != _dragCastStartXMm || selected.YMm != _dragCastStartYMm);
                if (changed)
                {
                    CommitEdit();
                }
            }
        }

        private void PlaceTerrainPiece(
            Mouse mouse,
            Vector3 point,
            int xMm,
            int yMm,
            string pieceKind
        )
        {
            if (!mouse.leftButton.wasPressedThisFrame)
            {
                return;
            }
            bool singlePoint =
                pieceKind == "boulder"
                || pieceKind == "grove"
                || pieceKind == "herd"
                || pieceKind == "spring";

            if (singlePoint)
            {
                var piece = new PlanEditor.Piece
                {
                    Id = _editor.NewId(pieceKind),
                    Kind = pieceKind,
                    LitresPerSecond = pieceKind == "spring" ? 1_500 : 0,
                    RadiusMm = pieceKind == "grove" ? 15_000 : (pieceKind == "herd" ? 20_000 : 0),
                    Animals = pieceKind == "herd" ? 60 : 0,
                };
                piece.Points.Add((xMm, yMm));
                _editor.Terrain.Add(piece);
                if (CommitEdit())
                {
                    _selectedPiece = piece.Id;
                    _selectedCast = null;
                }
                return;
            }

            if (_linePieceStart == null)
            {
                _linePieceStart = point;
                return;
            }

            var linePiece = new PlanEditor.Piece
            {
                Id = _editor.NewId(pieceKind),
                Kind = pieceKind,
                WidthMm =
                    pieceKind == "channel"
                        ? 4_500
                        : (
                            pieceKind == "wooden-bridge"
                                ? 4_500
                                : (pieceKind == "footbridge" ? 3_000 : 0)
                        ),
                DepthMm = pieceKind == "channel" ? 1_500 : (pieceKind == "hollow" ? 2_000 : 0),
                HeightMm = pieceKind == "ridge" ? 2_000 : 0,
            };
            linePiece.Points.Add(
                (
                    Mathf.RoundToInt(_linePieceStart.Value.x * 1000),
                    Mathf.RoundToInt(_linePieceStart.Value.z * 1000)
                )
            );
            linePiece.Points.Add((xMm, yMm));
            _linePieceStart = null;
            _editor.Terrain.Add(linePiece);
            if (CommitEdit())
            {
                _selectedPiece = linePiece.Id;
                _selectedCast = null;
            }
        }

        private Color CastColor(PlanEditor.Cast cast, bool fizzled)
        {
            if (fizzled)
            {
                return new Color(0.95f, 0.15f, 0.15f);
            }
            if (cast.Id == _selectedCast)
            {
                return Color.white;
            }
            switch (cast.Power)
            {
                case "lightning":
                    return new Color(1.0f, 0.85f, 0.20f);
                case "rot":
                    return new Color(0.62f, 0.82f, 0.28f);
                case "wind-shift":
                    return new Color(0.62f, 0.96f, 0.86f);
                default:
                    return new Color(0.30f, 0.75f, 1.0f);
            }
        }

        private void BuildScrubHerds(CauseEvent[] causes, int scrubTick)
        {
            if (_herds == null || _herds.Count == 0)
            {
                if (_scrubHerds != null)
                {
                    _scrubHerds.Count = 0;
                }
                return;
            }
            _herds.CopyTo(_scrubHerds);
            for (int h = 0; h < _scrubHerds.Count; h++)
            {
                _scrubHerds.Mode[h] = SalvoAndBlockerProjection.ResolveHerdAtTick(
                    _herds,
                    causes,
                    h,
                    scrubTick,
                    filterByTime: true,
                    out int headingUnits,
                    out int fear
                );
                _scrubHerds.HeadingUnits[h] = headingUnits;
                _scrubHerds.Fear[h] = fear;
            }
        }

        private void ChangeRadius(int deltaMm)
        {
            var activePower = _rules.Power(_activePowerId);
            int minActive = activePower != null ? activePower.MinRadiusMm : 10_000;
            int maxActive = activePower != null ? activePower.MaxRadiusMm : 100_000;
            _radiusMm = Mathf.Clamp(_radiusMm + deltaMm, minActive, maxActive);

            if (!string.IsNullOrEmpty(_selectedCast) && !_editor.IsDesignerCast(_selectedCast))
            {
                var cast = _editor.Casts.Find(c => c.Id == _selectedCast);
                if (cast != null)
                {
                    var power = _rules.Power(cast.Power);
                    int minR = power != null ? power.MinRadiusMm : 10_000;
                    int maxR = power != null ? power.MaxRadiusMm : 100_000;
                    int next = Mathf.Clamp(cast.RadiusMm + deltaMm, minR, maxR);
                    if (next != cast.RadiusMm)
                    {
                        cast.RadiusMm = next;
                        CommitEdit();
                    }
                }
            }
        }

        private void ResetPlan()
        {
            _editor = new PlanEditor(_loadedPlan, _map, _rules, _level, _loadedPlan);
            _selectedRegiment = null;
            _selectedCast = null;
            _selectedPiece = null;
            _dragRegiment = null;
            _linePieceStart = null;
            _ditchStart = null;
            _dragCastMode = DragCastMode.None;
            _playing = false;
            _watchingBattle = false;
            _scrubSeconds = 0f;
            _overlayDirty = true;
            _worker.Edit(_loadedPlan);
        }

        private bool CommitEdit()
        {
            if (_editor.Commit())
            {
                _worker.Edit(_editor.Plan);
                return true;
            }
            return false;
        }

        private bool PointOnMap(Vector2 screen, out Vector3 point)
        {
            point = default;
            var camera = Camera.main;
            if (
                camera == null
                || !Physics.Raycast(camera.ScreenPointToRay(screen), out var hit, 10_000f)
            )
            {
                return false;
            }
            point = hit.point;
            return true;
        }

        private string NearestRegiment(Vector3 point)
        {
            string best = null;
            float bestSq = 32f * 32f;
            foreach (var r in _editor.Army)
            {
                float dx = r.XMm / 1000f - point.x;
                float dz = r.YMm / 1000f - point.z;
                if (dx * dx + dz * dz < bestSq)
                {
                    bestSq = dx * dx + dz * dz;
                    best = r.Id;
                }
            }
            return best;
        }

        private void ShowTrace(Vector3 point)
        {
            if (!_reader.Read(_worker.Track, _scrubSeconds, out _, out var current, out _))
            {
                return;
            }
            int regiment = -1;
            float bestSq = 18f * 18f;
            for (int u = 0; u < current.Count; u++)
            {
                if (!current.Alive[u])
                {
                    continue;
                }
                float dx = current.X[u] - point.x;
                float dz = current.Z[u] - point.z;
                if (dx * dx + dz * dz < bestSq)
                {
                    bestSq = dx * dx + dz * dz;
                    regiment = current.Regiment[u];
                }
            }
            var events = _worker.ReadCauses();
            var plan = _worker.Plan;
            if (regiment < 0)
            {
                _trace = "";
                return;
            }
            int tick = (int)(_scrubSeconds * SimConstants.TicksPerSecond);
            if (
                regiment < _reader.RegimentSides.Length
                && _reader.RegimentSides[regiment] == Side.Neutral
            )
            {
                ShowHerdTrace(regiment, events, plan, tick);
                return;
            }
            int losses = 0;
            int latest = -1;
            for (int e = 0; e < events.Length; e++)
            {
                var ev = events[e];
                if (ev.Tick > tick || ev.Subject != regiment)
                {
                    continue;
                }
                if (CauseBreakdown.IsFatalEvent(ev))
                {
                    losses++;
                    latest = e;
                }
                else if (
                    (ev.Kind == CauseKind.RegimentSwept || ev.Kind == CauseKind.RegimentRouted)
                    && latest < 0
                )
                {
                    latest = e;
                }
            }
            if (latest < 0)
            {
                _trace =
                    CauseTrace.Regiment(regiment, plan)
                    + ": no losses by "
                    + CauseTrace.Clock(tick)
                    + ".";
                return;
            }
            var chain = CauseTrace.Walk(events, latest);
            var text =
                CauseTrace.Regiment(regiment, plan)
                + ": "
                + losses
                + " lost by "
                + CauseTrace.Clock(tick)
                + ".\n";
            for (int i = 0; i < chain.Count; i++)
            {
                text += (i == 0 ? "" : "\n  ← ") + CauseTrace.Describe(events[chain[i]], plan);
            }
            _trace = text;
        }

        private void ShowHerdTrace(int regiment, CauseEvent[] events, BattlePlan plan, int tick)
        {
            int herdIndex = -1;
            if (_herds != null)
            {
                for (int h = 0; h < _herds.Count; h++)
                {
                    if (_herds.Regiment[h] == regiment)
                    {
                        herdIndex = h;
                        break;
                    }
                }
            }
            int latest = -1;
            int incidents = 0;
            for (int e = 0; e < events.Length; e++)
            {
                CauseEvent ev = events[e];
                if (ev.Tick > tick)
                {
                    continue;
                }
                bool matchesHerd =
                    herdIndex >= 0
                    && ev.Subject == herdIndex
                    && (
                        ev.Kind == CauseKind.HerdAgitated
                        || ev.Kind == CauseKind.HerdStampeded
                        || ev.Kind == CauseKind.HerdScattered
                    );
                bool matchesRegiment = ev.Subject == regiment && CauseBreakdown.IsFatalEvent(ev);
                if (matchesHerd || matchesRegiment)
                {
                    incidents++;
                    latest = e;
                }
            }
            string label = herdIndex >= 0 ? "herd #" + herdIndex + " (cattle)" : "herd";
            if (latest < 0)
            {
                _trace = label + ": grazing calmly at " + CauseTrace.Clock(tick) + ".";
                return;
            }
            var chain = CauseTrace.Walk(events, latest);
            string text = label + ": " + incidents + " events by " + CauseTrace.Clock(tick) + ".\n";
            for (int i = 0; i < chain.Count; i++)
            {
                text += (i == 0 ? "" : "\n  ← ") + CauseTrace.Describe(events[chain[i]], plan);
            }
            _trace = text;
        }

        private void Screenshot()
        {
            if (_screenshotFile == null)
            {
                return;
            }
            if (_screenshotState == 0 && _worker.ReadProgress().Complete)
            {
                _scrubSeconds = _screenshotScrub;
                if (_reader.Read(_worker.Track, _scrubSeconds, out _, out var current, out _))
                {
                    var events = _worker.ReadCauses();
                    var losses = new Dictionary<int, int>();
                    int worst = -1;
                    foreach (var e in events)
                    {
                        if (
                            CauseBreakdown.IsFatalEvent(e)
                            && e.Tick <= _scrubSeconds * SimConstants.TicksPerSecond
                        )
                        {
                            losses.TryGetValue(e.Subject, out int n);
                            losses[e.Subject] = n + 1;
                            if (worst < 0 || losses[e.Subject] > losses[worst])
                            {
                                worst = e.Subject;
                            }
                        }
                    }
                    for (int u = 0; worst >= 0 && u < current.Count; u++)
                    {
                        if (current.Alive[u] && current.Regiment[u] == worst)
                        {
                            ShowTrace(new Vector3(current.X[u], 0, current.Z[u]));
                            break;
                        }
                    }
                }
                _screenshotState = 1;
            }
            else if (_screenshotState == 1)
            {
                _screenshotState = 2;
            }
            else if (_screenshotState == 2)
            {
                ScreenCapture.CaptureScreenshot(_screenshotFile);
                _screenshotState = 3;
            }
            else if (_screenshotState == 3)
            {
                Application.Quit(0);
            }
        }

        private void Measure()
        {
            if (_measureFile == null)
            {
                return;
            }
            var progress = _worker.ReadProgress();
            switch (_measureStage)
            {
                case 0 when progress.Complete:
                    if (_editor.Casts.Count == 0)
                    {
                        _editor.Casts.Add(
                            new PlanEditor.Cast
                            {
                                Id = "measure",
                                Power = "rain",
                                Tick = 20,
                                XMm = _map.WidthMm / 2,
                                YMm = _map.DepthMm - 40_000,
                                RadiusMm = 40_000,
                            }
                        );
                    }
                    else
                    {
                        _editor.Casts[0].Tick += 200;
                    }
                    CommitEdit();
                    _measureStage = 1;
                    break;
                case 1 when progress.Edits == _worker.Posted && progress.Complete:
                    _measureStage = 2;
                    _measureStart = Time.realtimeSinceStartup;
                    _playing = false;
                    File.WriteAllText(
                        _measureFile,
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "edit_resumed_at {0}\nfirst_30s_ms {1:0}\nfull_ms {2:0}\n",
                            progress.ResumedAt,
                            progress.FirstWindowMs,
                            progress.FillMs
                        )
                    );
                    break;
                case 2:
                    float t = Time.realtimeSinceStartup - _measureStart;
                    _scrubSeconds = Mathf.PingPong(t * 60f, EndSeconds);
                    if (t > 0.5f)
                    {
                        _frameMs.Add(Time.unscaledDeltaTime * 1000f);
                    }
                    if (t > 5.5f)
                    {
                        _frameMs.Sort();
                        float mean = 0;
                        foreach (float f in _frameMs)
                        {
                            mean += f / _frameMs.Count;
                        }
                        File.AppendAllText(
                            _measureFile,
                            string.Format(
                                CultureInfo.InvariantCulture,
                                "scrub_mean_fps {0:0.0}\nscrub_p95_ms {1:0.00}\nunits {2}\n",
                                1000f / mean,
                                _frameMs[(int)(_frameMs.Count * 0.95f)],
                                _reader.Capacity
                            )
                        );
                        _measureStage = 3;
                        Application.Quit(0);
                    }
                    break;
            }
        }

        private static string CommandLineValue(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        private static bool TryParseVec3(string raw, out Vector3 value)
        {
            value = Vector3.zero;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }
            string[] parts = raw.Split(',');
            if (parts.Length != 3)
            {
                return false;
            }
            if (
                float.TryParse(
                    parts[0],
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out float x
                )
                && float.TryParse(
                    parts[1],
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out float y
                )
                && float.TryParse(
                    parts[2],
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out float z
                )
            )
            {
                value = new Vector3(x, y, z);
                return true;
            }
            return false;
        }
    }
}
