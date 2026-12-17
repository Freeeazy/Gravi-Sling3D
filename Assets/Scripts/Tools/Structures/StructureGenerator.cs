using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace GraviSling.Structures
{
    /// <summary>
    /// Cell-grid megastructure generator.
    ///  1. Builds a 3D grid of cells (Y up) from a BuildingShape (podium, setbacks, spire, atrium, core).
    ///  2. Carves it with damage volumes (child StructureDamageVolume components + seeded random tunnels/impacts + erosion).
    ///  3. Walks every cell FACE and decides what goes there (facade, broken wall, slab, roof, column...).
    ///  4. Builds each piece from the graybox kit (or a prefab from a StructureKit), merges the boxes into one mesh
    ///     per band of floors, and adds box colliders.
    /// Everything is generated under a child called "_Generated". By default it is not saved into the scene
    /// (it rebuilds from the seed on load), which keeps the .unity file small.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class StructureGenerator : MonoBehaviour, ICarveHost
    {
        public const string GeneratedRootName = "_Generated";

        [Header("Layout")]
        public int seed = 1234;
        [Tooltip("Size of one cell in meters (X, floor height, Z). The player ship collider is about 7 x 1.6 x 6.6.")]
        public Vector3 cellSize = new Vector3(20f, 14f, 20f);
        public BuildingShape shape = new BuildingShape();

        [Header("Facade")]
        [Range(0f, 1f)] public float windowChance = 0.75f;
        [Tooltip("Every Nth floor is a solid mechanical floor. 0 = none.")]
        [Min(0)] public int mechanicalFloorEvery = 8;
        [Range(0f, 1f)] public float interiorWallChance = 0.15f;
        [Range(0f, 1f)] public float pipeChance = 0.12f;

        [Header("Damage")]
        [Tooltip("Use StructureDamageVolume components found under this object.")]
        public bool useChildVolumes = true;
        [Min(0)] public int randomTunnels = 0;
        public Vector2 randomTunnelRadius = new Vector2(24f, 32f);
        [Range(0f, 45f)] public float randomTunnelMaxPitch = 12f;
        [Min(0)] public int randomImpacts = 3;
        public Vector2 randomImpactRadius = new Vector2(18f, 34f);
        [Tooltip("Tunnels/capsules always clear at least this radius around their axis (ship radius + a couple of meters).")]
        [Min(0f)] public float tunnelClearRadius = 8f;
        [Tooltip("Chance per exposed cell (per pass) to crumble away. Higher floors crumble more.")]
        [Range(0f, 0.5f)] public float erosion = 0.06f;
        [Range(0, 4)] public int erosionPasses = 2;
        [Tooltip("Broken crown, torn-off base, core breaches and skylights.")]
        public CollapseSettings collapse = new CollapseSettings();

        [Header("Dressing")]
        [Range(0f, 1f)] public float rimDressingChance = 0.35f;
        [Range(0f, 1f)] public float glassShardChance = 0.3f;
        [Range(0f, 1f)] public float debrisDensity = 0.2f;
        public Vector2 debrisSize = new Vector2(2f, 9f);

        [Header("Graybox")]
        public GrayboxSettings graybox = new GrayboxSettings();

        [Header("Output")]
        [Tooltip("Optional: replace graybox pieces with prefabs.")]
        public StructureKit kit;
        [Tooltip("Concrete, Metal, Glass, LitWindow, Core, Accent. Empty slots use built-in placeholder materials.")]
        public Material[] materials = new Material[StructureMeshBuilder.MatCount];
        [Min(1)] public int floorsPerChunk = 8;
        [Tooltip("Off: generated objects are rebuilt on load and never saved (small scene file). On: saved into the scene.")]
        public bool persistGenerated = false;
        [Tooltip("Rebuild automatically in the editor when settings or damage volumes change.")]
        public bool autoRebuildInEditor = true;
        [Tooltip("Ship radius used by 'Validate Fly-Through'.")]
        [Min(0.1f)] public float validationShipRadius = 5f;

        [Header("Bake")]
        [Tooltip("Where 'Bake To Prefab' writes the prefab, its meshes and (if needed) materials.")]
        public string bakeFolder = "Assets/Prefabs/CustomStructures";
        [Tooltip("Prefab name. Empty = <object name>_s<seed>. Baking again with the same name overwrites it in place.")]
        public string bakeName = "";
        [Tooltip("Bake: merge touching box colliders into bigger boxes. Same collision shape, far fewer colliders.")]
        public bool bakeMergeColliders = true;
        [Tooltip("Bake: colliders may also merge when their edges are within this many meters of each other (broken stumps of slightly different heights). The merged box can stick out this far past the visible geometry. 0 = exact.")]
        [Range(0f, 1f)] public float bakeColliderTolerance = 0.5f;
        [Tooltip("Bake: drop faces hidden inside the structure and merge flat surfaces into large quads. Same look, far fewer vertices.")]
        public bool bakeOptimizeMeshes = true;

        [NonSerialized] public string lastStats = "";

        public string ResolveBakeName()
        {
            string n = string.IsNullOrWhiteSpace(bakeName) ? name + "_s" + seed : bakeName.Trim();
            foreach (char c in System.IO.Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
            return n;
        }

        // ---- grid ----
        int dimX, dimY, dimZ;
        CellState[] cells;
        byte[] cause;   // why a cell was destroyed: 1 = collapse/erosion, 2 = damage volume
        const byte CauseCollapse = 1, CauseVolume = 2;
        readonly List<Mesh> generatedMeshes = new List<Mesh>();
        // Every graybox box of the last Generate(), per chunk, in generator-local space. Used by Bake To Prefab.
        [NonSerialized] List<BoxSpec>[] bakeBoxes;
        [NonSerialized] string[] bakeChunkNames;
        static Material[] s_defaultMats;

        static readonly Vector3Int[] HorizDirs =
        {
            new Vector3Int(1, 0, 0), new Vector3Int(-1, 0, 0), new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1)
        };

        public int DimX { get { return dimX; } }
        public int DimY { get { return dimY; } }
        public int DimZ { get { return dimZ; } }

        // =====================================================================
        // Lifecycle
        // =====================================================================

        void OnEnable()
        {
            bool need = !persistGenerated || FindGeneratedRoot() == null;
            if (!need) return;

            if (Application.isPlaying)
            {
                Generate();
            }
            else
            {
#if UNITY_EDITOR
                RequestEditorRebuild(true);
#endif
            }
        }

        void OnDisable()
        {
            if (!persistGenerated) ReleaseMeshes();
        }

        void OnValidate()
        {
            cellSize = Vector3.Max(cellSize, new Vector3(1f, 1f, 1f));
            if (materials == null || materials.Length != StructureMeshBuilder.MatCount)
            {
                var m = new Material[StructureMeshBuilder.MatCount];
                if (materials != null) Array.Copy(materials, m, Mathf.Min(materials.Length, m.Length));
                materials = m;
            }
#if UNITY_EDITOR
            RequestEditorRebuild(false);
#endif
        }

#if UNITY_EDITOR
        [NonSerialized] double rebuildAt = -1;

        public void RequestEditorRebuild(bool force = false)
        {
            if (Application.isPlaying) return;
            if (!force && !autoRebuildInEditor) return;
            rebuildAt = EditorApplication.timeSinceStartup + 0.2;
            EditorApplication.update -= EditorTick;
            EditorApplication.update += EditorTick;
        }

        void EditorTick()
        {
            if (this == null) { EditorApplication.update -= EditorTick; return; }
            if (rebuildAt < 0 || EditorApplication.timeSinceStartup < rebuildAt) return;
            rebuildAt = -1;
            EditorApplication.update -= EditorTick;
            if (!isActiveAndEnabled || Application.isPlaying) return;
            Generate();
        }
#else
        public void RequestEditorRebuild(bool force = false) { }
#endif

        // =====================================================================
        // Public API
        // =====================================================================

        /// <summary>True when the boxes of the current output are in memory (false after a domain reload until regenerated).</summary>
        public bool HasBakeBoxes { get { return bakeBoxes != null && FindGeneratedRoot() != null; } }

        /// <summary>Boxes of one generated chunk (by chunk object name), for bake-time optimization.</summary>
        public bool TryGetBakeBoxes(string chunkName, out List<BoxSpec> boxes)
        {
            boxes = null;
            if (bakeBoxes == null) return false;
            for (int i = 0; i < bakeBoxes.Length; i++)
                if (bakeBoxes[i] != null && bakeChunkNames[i] == chunkName) { boxes = bakeBoxes[i]; return true; }
            return false;
        }

        /// <summary>All chunks' boxes (entries can be null).</summary>
        public List<BoxSpec>[] AllBakeBoxes { get { return bakeBoxes; } }

        /// <summary>Material used for a StructureMat slot (assigned or built-in placeholder).</summary>
        public Material MaterialForSlot(int slot) { return GetMaterial(slot); }

        public Transform FindGeneratedRoot()
        {
            for (int i = 0; i < transform.childCount; i++)
            {
                Transform c = transform.GetChild(i);
                if (c.name == GeneratedRootName) return c;
            }
            return null;
        }

        public void Clear()
        {
            ReleaseMeshes();
            bakeBoxes = null;
            bakeChunkNames = null;
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Transform c = transform.GetChild(i);
                if (c.name != GeneratedRootName) continue;
                foreach (MeshFilter mf in c.GetComponentsInChildren<MeshFilter>(true))
                {
                    Mesh m = mf.sharedMesh;
                    if (m != null && m.name.StartsWith("StructureChunk") && !IsAsset(m)) DestroyImmediate(m);
                }
                DestroyImmediate(c.gameObject);
            }
        }

        public Vector3 CellCenter(int x, int y, int z)
        {
            return new Vector3(
                (x + 0.5f - dimX * 0.5f) * cellSize.x,
                (y + 0.5f) * cellSize.y,
                (z + 0.5f - dimZ * 0.5f) * cellSize.z);
        }

        public CellState Get(int x, int y, int z)
        {
            if (x < 0 || y < 0 || z < 0 || x >= dimX || y >= dimY || z >= dimZ) return CellState.Empty;
            return cells[(y * dimZ + z) * dimX + x];
        }

        void Set(int x, int y, int z, CellState s)
        {
            cells[(y * dimZ + z) * dimX + x] = s;
        }

        void Kill(int x, int y, int z, byte why)
        {
            int i = (y * dimZ + z) * dimX + x;
            cells[i] = CellState.Destroyed;
            cause[i] = why;
        }

        byte GetCause(int x, int y, int z)
        {
            if (x < 0 || y < 0 || z < 0 || x >= dimX || y >= dimY || z >= dimZ) return 0;
            return cause[(y * dimZ + z) * dimX + x];
        }

        static bool Built(CellState s) { return s == CellState.Solid || s == CellState.Core; }

        /// <summary>Hand-placed volumes plus seeded random ones, in generator-local space.</summary>
        public void CollectCarveVolumes(List<CarveVolume> output)
        {
            output.Clear();
            if (useChildVolumes)
            {
                foreach (StructureDamageVolume v in GetComponentsInChildren<StructureDamageVolume>(false))
                    if (v.isActiveAndEnabled) output.Add(v.ToCarveVolume(transform));
            }
            GetRandomCarveVolumes(output);
        }

        /// <summary>The seeded random tunnels and impacts (appended to output). Needs the shape grid, so it fills it.</summary>
        public void GetRandomCarveVolumes(List<CarveVolume> output)
        {
            if (randomTunnels <= 0 && randomImpacts <= 0) return;
            FillShape(); // always pick from the clean, uncarved shape

            var rng = new System.Random(seed * 31 + 7);
            float W = dimX * cellSize.x, H = dimY * cellSize.y, D = dimZ * cellSize.z;
            float L = new Vector3(W, H, D).magnitude;

            for (int i = 0; i < randomTunnels; i++)
            {
                Vector3 p = new Vector3(Rf(rng, -0.2f, 0.2f) * W, Rf(rng, 0.2f, 0.85f) * H, Rf(rng, -0.2f, 0.2f) * D);
                Vector3 dir = Quaternion.Euler(Rf(rng, -randomTunnelMaxPitch, randomTunnelMaxPitch), Rf(rng, 0f, 360f), 0f) * Vector3.forward;
                CarveVolume v = new CarveVolume();
                v.shape = CarveShape.Tunnel;
                v.a = p - dir * L;
                v.b = p + dir * L;
                v.radius = Rf(rng, randomTunnelRadius.x, randomTunnelRadius.y);
                v.jaggedness = 0.15f;
                v.guaranteeClearance = true;
                output.Add(v);
            }

            if (randomImpacts > 0)
            {
                // Pick exposed facade cells and blow a sphere into them from outside.
                var exposed = new List<Vector3Int>();
                for (int y = 0; y < dimY; y++)
                    for (int z = 0; z < dimZ; z++)
                        for (int x = 0; x < dimX; x++)
                        {
                            if (Get(x, y, z) != CellState.Solid) continue;
                            for (int d = 0; d < 4; d++)
                            {
                                Vector3Int n = HorizDirs[d];
                                if (Get(x + n.x, y, z + n.z) == CellState.Empty) { exposed.Add(new Vector3Int(x, y, z) * 4 + new Vector3Int(d, 0, 0)); break; }
                            }
                        }

                for (int i = 0; i < randomImpacts && exposed.Count > 0; i++)
                {
                    Vector3Int e = exposed[rng.Next(exposed.Count)];
                    int d = e.x & 3;
                    Vector3Int c = new Vector3Int(e.x >> 2, e.y >> 2, e.z >> 2);
                    Vector3 outward = HorizDirs[d];
                    float r = Rf(rng, randomImpactRadius.x, randomImpactRadius.y);
                    Vector3 center = CellCenter(c.x, c.y, c.z) + outward * Rf(rng, 0f, 0.4f) * r;
                    CarveVolume v = new CarveVolume();
                    v.shape = CarveShape.Sphere;
                    v.a = center;
                    v.b = center;
                    v.radius = r;
                    v.jaggedness = 0.25f;
                    v.guaranteeClearance = false;
                    output.Add(v);
                }
            }
        }

        // =====================================================================
        // Generation
        // =====================================================================

        public void Generate()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Clear();

            FillShape();
            var volumes = new List<CarveVolume>();
            CollectCarveVolumes(volumes);   // random impacts are chosen on the clean shape
            Erode();
            Collapse();
            int destroyed = Carve(volumes);

            var placements = new List<PiecePlacement>(dimX * dimY * dimZ * 4);
            EmitPieces(placements);
            EmitDebris(placements, volumes);

            BuildOutput(placements, out int boxes, out int colliders, out int verts, out int prefabs);

            sw.Stop();
            lastStats = string.Format("{0}x{1}x{2} cells ({3:0}m tall), {4} destroyed, {5} pieces, {6} boxes, {7} colliders, {8:N0} verts, {9} prefabs, {10} ms",
                dimX, dimY, dimZ, dimY * cellSize.y, destroyed, placements.Count, boxes, colliders, verts, prefabs, sw.ElapsedMilliseconds);
        }

        void FillShape()
        {
            BuildingShape s = shape;
            dimX = Mathf.Max(1, s.footprintX + 2 * s.podiumExtra);
            dimZ = Mathf.Max(1, s.footprintZ + 2 * s.podiumExtra);
            dimY = Mathf.Max(1, s.floors);
            cells = new CellState[dimX * dimY * dimZ];
            cause = new byte[cells.Length];

            float cx = (dimX - 1) * 0.5f;
            float cz = (dimZ - 1) * 0.5f;
            bool atrium = s.archetype == BuildingArchetype.Arcology && s.atriumRadius > 0;
            bool core = s.coreShaft && !atrium;
            bool stepped = s.archetype == BuildingArchetype.Stepped || s.archetype == BuildingArchetype.Spire;

            // Core cell range (1 cell for odd sizes, 2 for even).
            int coreMinX = Mathf.FloorToInt(cx - 0.6f) + 1, coreMaxX = Mathf.CeilToInt(cx + 0.6f) - 1;
            int coreMinZ = Mathf.FloorToInt(cz - 0.6f) + 1, coreMaxZ = Mathf.CeilToInt(cz + 0.6f) - 1;

            // Per-side insets for every floor: 0 = -X, 1 = +X, 2 = -Z, 3 = +Z.
            var rng = new System.Random(seed * 7 + 3);
            var ins = new int[4];
            var levels = new int[dimY, 4];
            int[] tubeTop = BuildTubeHeights(s, rng);

            for (int y = 0; y < dimY; y++)
            {
                if (y < s.podiumFloors)
                {
                    ins[0] = ins[1] = ins[2] = ins[3] = 0;
                }
                else if (y == s.podiumFloors || (y == 0 && s.podiumFloors <= 0))
                {
                    // Tower rises out of the podium, possibly off-center.
                    for (int k = 0; k < 4; k++)
                        ins[k] = s.archetype == BuildingArchetype.Bundled ? s.podiumExtra : Retreat(rng, s.podiumExtra, s.setbackAsymmetry);
                    EnsureOneSideMoved(rng, ins, s.podiumExtra);
                }
                else if (stepped && s.setbackEvery > 0 && (y - s.podiumFloors) % s.setbackEvery == 0)
                {
                    int before = ins[0] + ins[1] + ins[2] + ins[3];
                    for (int k = 0; k < 4; k++) ins[k] += Retreat(rng, s.setbackAmount, s.setbackAsymmetry);
                    if (ins[0] + ins[1] + ins[2] + ins[3] == before && s.setbackAmount > 0) ins[rng.Next(4)] += s.setbackAmount;
                }

                // Keep the core wrapped in floors and respect the minimum footprint.
                int m = core ? s.coreMargin : 0;
                ins[0] = Mathf.Clamp(ins[0], 0, Mathf.Max(0, coreMinX - m));
                ins[1] = Mathf.Clamp(ins[1], 0, Mathf.Max(0, dimX - 1 - coreMaxX - m));
                ins[2] = Mathf.Clamp(ins[2], 0, Mathf.Max(0, coreMinZ - m));
                ins[3] = Mathf.Clamp(ins[3], 0, Mathf.Max(0, dimZ - 1 - coreMaxZ - m));
                FitMin(ref ins[0], ref ins[1], dimX, s.minFootprint);
                FitMin(ref ins[2], ref ins[3], dimZ, s.minFootprint);

                for (int k = 0; k < 4; k++) levels[y, k] = ins[k];

                // Spire taper (symmetric, on top of the uneven setbacks; allowed to close in on the core).
                if (s.archetype == BuildingArchetype.Spire && s.spireFloors > 0 && y >= dimY - s.spireFloors)
                {
                    float t = (y - (dimY - s.spireFloors) + 1) / (float)s.spireFloors;
                    int extra = Mathf.RoundToInt(t * Mathf.Max(dimX, dimZ) * 0.5f);
                    levels[y, 0] = Mathf.Min(levels[y, 0] + extra, coreMinX);
                    levels[y, 1] = Mathf.Min(levels[y, 1] + extra, dimX - 1 - coreMaxX);
                    levels[y, 2] = Mathf.Min(levels[y, 2] + extra, coreMinZ);
                    levels[y, 3] = Mathf.Min(levels[y, 3] + extra, dimZ - 1 - coreMaxZ);
                }
            }

            for (int y = 0; y < dimY; y++)
                for (int z = 0; z < dimZ; z++)
                    for (int x = 0; x < dimX; x++)
                    {
                        bool inside = x >= levels[y, 0] && x < dimX - levels[y, 1] && z >= levels[y, 2] && z < dimZ - levels[y, 3];
                        if (!inside) continue;

                        if (s.archetype == BuildingArchetype.Bundled && y >= s.podiumFloors)
                        {
                            int tx = TubeIndex(x - s.podiumExtra, s.footprintX, s.tubesX);
                            int tz = TubeIndex(z - s.podiumExtra, s.footprintZ, s.tubesZ);
                            if (y >= tubeTop[tz * s.tubesX + tx]) continue;
                        }

                        CellState st = CellState.Solid;
                        if (core && x >= coreMinX && x <= coreMaxX && z >= coreMinZ && z <= coreMaxZ) st = CellState.Core;
                        if (atrium && y >= s.podiumFloors && y < dimY - 1 &&
                            Mathf.Abs(x - cx) < s.atriumRadius && Mathf.Abs(z - cz) < s.atriumRadius) st = CellState.Empty;
                        Set(x, y, z, st);
                    }
        }

        static int Retreat(System.Random r, int amount, float asym)
        {
            double v = r.NextDouble();
            if (v < asym * 0.45) return 0;                 // this side stays flush
            if (v > 1.0 - asym * 0.35) return amount * 2;  // this side jumps back hard
            return amount;
        }

        static void EnsureOneSideMoved(System.Random r, int[] ins, int amount)
        {
            if (amount <= 0) return;
            if (ins[0] + ins[1] + ins[2] + ins[3] == 0) ins[r.Next(4)] = amount;
        }

        static void FitMin(ref int a, ref int b, int dim, int min)
        {
            min = Mathf.Clamp(min, 1, dim);
            while (dim - a - b < min)
            {
                if (a >= b && a > 0) a--;
                else if (b > 0) b--;
                else break;
            }
        }

        static int TubeIndex(int local, int footprint, int tubes)
        {
            if (tubes <= 1 || footprint <= 0) return 0;
            return Mathf.Clamp(local * tubes / footprint, 0, tubes - 1);
        }

        /// <summary>Bundled archetype: floor at which each tube stops. Center tube(s) run full height.</summary>
        int[] BuildTubeHeights(BuildingShape s, System.Random rng)
        {
            int tx = Mathf.Max(1, s.tubesX), tz = Mathf.Max(1, s.tubesZ);
            var tops = new int[tx * tz];
            int above = Mathf.Max(1, dimY - s.podiumFloors);
            // A few shared height "tiers" so tubes stop in groups, like the real thing.
            float[] tiers = { s.minTubeHeight, Mathf.Lerp(s.minTubeHeight, 1f, 0.4f), Mathf.Lerp(s.minTubeHeight, 1f, 0.75f), 1f };
            for (int z = 0; z < tz; z++)
                for (int x = 0; x < tx; x++)
                {
                    bool center = Mathf.Abs(x - (tx - 1) * 0.5f) < 0.6f && Mathf.Abs(z - (tz - 1) * 0.5f) < 0.6f;
                    float f = center ? 1f : tiers[rng.Next(tiers.Length - 1) + (rng.NextDouble() < 0.25 ? 1 : 0)];
                    tops[z * tx + x] = s.podiumFloors + Mathf.Max(1, Mathf.RoundToInt(above * f));
                }
            return tops;
        }

        void Erode()
        {
            if (erosion <= 0f || erosionPasses <= 0) return;
            var toKill = new List<int>();
            for (int pass = 0; pass < erosionPasses; pass++)
            {
                toKill.Clear();
                for (int y = 0; y < dimY; y++)
                    for (int z = 0; z < dimZ; z++)
                        for (int x = 0; x < dimX; x++)
                        {
                            if (Get(x, y, z) != CellState.Solid) continue;
                            bool exposed = !Built(Get(x, y + 1, z)); // out of bounds counts as open
                            for (int d = 0; d < 4 && !exposed; d++)
                                if (!Built(Get(x + HorizDirs[d].x, y, z + HorizDirs[d].z))) exposed = true;
                            if (!exposed) continue;

                            float p = erosion * Mathf.Lerp(0.4f, 1.6f, y / (float)dimY);
                            if (StructureHash.Hash01(x, y, z, seed + 101 + pass * 17) < p)
                                toKill.Add((y * dimZ + z) * dimX + x);
                        }
                for (int i = 0; i < toKill.Count; i++) { cells[toKill[i]] = CellState.Destroyed; cause[toKill[i]] = CauseCollapse; }
            }
        }

        /// <summary>Broken crown and torn-off base: crumble the top and bottom of every cell column by a ragged amount.</summary>
        void Collapse()
        {
            CollapseSettings c = collapse;
            if (c == null) return;
            int buildingTop = -1;
            for (int i = cells.Length - 1; i >= 0 && buildingTop < 0; i--)
                if (Built(cells[i])) buildingTop = i / (dimX * dimZ);

            for (int z = 0; z < dimZ; z++)
                for (int x = 0; x < dimX; x++)
                {
                    int top = -1, bottom = -1;
                    for (int y = dimY - 1; y >= 0; y--) if (Built(Get(x, y, z))) { top = y; break; }
                    for (int y = 0; y < dimY; y++) if (Built(Get(x, y, z))) { bottom = y; break; }
                    if (top < 0) continue;

                    // Smooth-ish noise across neighboring columns so the break line looks torn, not random static.
                    float n1 = ColumnNoise(x, z, 211);
                    float n2 = ColumnNoise(x, z, 307);

                    float crown = c.crownDamage * (top >= buildingTop - 1 ? 1f : c.terraceDamage);
                    // Squared noise: most columns lose a little, a few lose a lot -> ragged break line.
                    int crownLoss = Mathf.RoundToInt(c.crownDepth * crown * 2f * n1 * n1);
                    int baseLoss = Mathf.RoundToInt(c.baseDepth * c.baseDamage * 2f * n2 * n2);

                    for (int k = 0; k < crownLoss && top - k >= 0; k++) CollapseCell(x, top - k, z, k, crownLoss);
                    for (int k = 0; k < baseLoss && bottom + k < dimY; k++) CollapseCell(x, bottom + k, z, k, baseLoss);
                }
        }

        void CollapseCell(int x, int y, int z, int depthIndex, int depthTotal)
        {
            CellState s = Get(x, y, z);
            if (s == CellState.Solid) { Kill(x, y, z, CauseCollapse); return; }
            if (s == CellState.Core)
            {
                // The spine is tougher: it only loses the first part of the run, so it sticks up past the broken floors.
                if (depthIndex < Mathf.RoundToInt(depthTotal * (1f - collapse.coreToughness))) Kill(x, y, z, CauseCollapse);
            }
        }

        float ColumnNoise(int x, int z, int salt)
        {
            // Average of this column and its neighbors' hashes (cheap blur), stretched back toward 0..1.
            float sum = 0f;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                    sum += StructureHash.Hash01(x + dx, 0, z + dz, seed + salt) * (dx == 0 && dz == 0 ? 2f : 1f);
            float avg = sum / 10f;
            return Mathf.Clamp01((avg - 0.5f) * 2.2f + 0.5f) * 0.6f + StructureHash.Hash01(x, 1, z, seed + salt) * 0.4f;
        }

        int Carve(List<CarveVolume> volumes)
        {
            int count = 0;
            float halfDiag = cellSize.magnitude * 0.5f;
            for (int y = 0; y < dimY; y++)
                for (int z = 0; z < dimZ; z++)
                    for (int x = 0; x < dimX; x++)
                    {
                        CellState s = Get(x, y, z);
                        if (s == CellState.Destroyed) { count++; continue; }
                        if (!Built(s)) continue;
                        Vector3 c = CellCenter(x, y, z);

                        for (int v = 0; v < volumes.Count; v++)
                        {
                            CarveVolume vol = volumes[v];
                            float d = vol.DistanceToAxis(c, out bool within);
                            if (!within) continue;

                            bool hit = vol.guaranteeClearance && d <= tunnelClearRadius + halfDiag;
                            if (!hit)
                            {
                                float j = StructureHash.Hash01(x, y, z, seed + 7919 * (v + 1)) * 2f - 1f;
                                hit = d <= vol.radius * (1f + vol.jaggedness * j);
                            }
                            if (hit)
                            {
                                Kill(x, y, z, CauseVolume);
                                count++;
                                break;
                            }
                        }
                    }
            return count;
        }

        // =====================================================================
        // Face rules
        // =====================================================================

        void EmitPieces(List<PiecePlacement> o)
        {
            float slabT = graybox.slabThickness;
            int chunkCount = Mathf.CeilToInt(dimY / (float)floorsPerChunk);
            bool antennaPlaced = !shape.antenna;
            int topCoreY = -1;
            for (int y = dimY - 1; y >= 0 && topCoreY < 0; y--)
                for (int z = 0; z < dimZ && topCoreY < 0; z++)
                    for (int x = 0; x < dimX; x++)
                        if (Get(x, y, z) == CellState.Core) { topCoreY = y; break; }

            for (int y = 0; y < dimY; y++)
            {
                int chunk = Mathf.Min(chunkCount - 1, y / floorsPerChunk);
                bool mechFloor = mechanicalFloorEvery > 0 && (y % mechanicalFloorEvery) == mechanicalFloorEvery - 1;
                bool podium = y < shape.podiumFloors;

                for (int z = 0; z < dimZ; z++)
                    for (int x = 0; x < dimX; x++)
                    {
                        CellState s = Get(x, y, z);
                        if (!Built(s)) continue;
                        bool isCore = s == CellState.Core;
                        Vector3 c = CellCenter(x, y, z);
                        Vector3 floorC = c - Vector3.up * (cellSize.y * 0.5f);
                        Vector3 topC = c + Vector3.up * (cellSize.y * 0.5f);

                        int destroyedMask = 0;
                        int openMask = 0;
                        for (int d = 0; d < 4; d++)
                        {
                            CellState n = Get(x + HorizDirs[d].x, y, z + HorizDirs[d].z);
                            if (n == CellState.Destroyed) destroyedMask |= 1 << d;
                            if (!Built(n)) openMask |= 1 << d;
                        }
                        CellState below = Get(x, y - 1, z);
                        CellState above = Get(x, y + 1, z);
                        bool rim = destroyedMask != 0 || below == CellState.Destroyed || above == CellState.Destroyed;

                        int coreMask = 0; // sides that face another core cell (the inside of the shaft)
                        if (isCore)
                            for (int d = 0; d < 4; d++)
                                if (Get(x + HorizDirs[d].x, y, z + HorizDirs[d].z) == CellState.Core) coreMask |= 1 << d;

                        // ---- floor ----
                        if (!isCore)
                        {
                            int mask = destroyedMask | (below == CellState.Destroyed ? 16 : 0);
                            Add(o, mask != 0 ? StructurePiece.FloorSlabBroken : StructurePiece.FloorSlab,
                                floorC, Quaternion.identity, cellSize, mask, chunk, x, y, z, 0);
                        }
                        // Core cells never get a floor or cap: the shaft is open top to bottom so you can fly through it.

                        // ---- top ----
                        if (!isCore && above == CellState.Empty)
                        {
                            int roofMask = openMask;
                            if (Hash01(x, y, z, 720) < collapse.skylightChance)
                            {
                                roofMask |= 32;
                                float brokenChance = collapse.brokenSkylightChance + (rim ? 0.4f : 0f);
                                if (Hash01(x, y, z, 721) < brokenChance) roofMask |= 64;
                            }
                            Add(o, StructurePiece.RoofCap, topC, Quaternion.identity, cellSize, roofMask, chunk, x, y, z, 0);
                        }

                        if (!antennaPlaced && isCore && y == topCoreY)
                        {
                            // The antenna has been knocked off: it drifts near the top as debris (no colliders).
                            antennaPlaced = true;
                            var arng = new System.Random(StructureHash.Hash(x, y, z, seed + 1));
                            Vector3 side = Quaternion.Euler(0f, Rf(arng, 0f, 360f), 0f) * Vector3.forward;
                            Vector3 pos = topC + Vector3.up * cellSize.y * Rf(arng, 1f, 3f) + side * cellSize.x * Rf(arng, 0.5f, 2f);
                            Quaternion tilt = Quaternion.Euler(Rf(arng, 25f, 75f), Rf(arng, 0f, 360f), Rf(arng, -20f, 20f));
                            Add(o, StructurePiece.Antenna, pos, tilt,
                                new Vector3(cellSize.x, cellSize.y * 4f, cellSize.z), 0,
                                Mathf.CeilToInt(dimY / (float)floorsPerChunk), x, y, z, 1);
                        }

                        // ---- walls ----
                        for (int d = 0; d < 4; d++)
                        {
                            Vector3Int dir = HorizDirs[d];
                            CellState n = Get(x + dir.x, y, z + dir.z);
                            Vector3 dirV = new Vector3(dir.x, 0f, dir.z);
                            float half = dir.x != 0 ? cellSize.x * 0.5f : cellSize.z * 0.5f;
                            float width = dir.x != 0 ? cellSize.z : cellSize.x;
                            Vector3 facePos = c + dirV * half;
                            Quaternion rot = Quaternion.LookRotation(dirV, Vector3.up);
                            Vector3 dims = new Vector3(width, cellSize.y, cellSize.x);
                            int salt = 10 + d;

                            if (isCore)
                            {
                                if (n == CellState.Core) continue;
                                // Where a tunnel/impact hit the core, the shaft just opens cleanly into the hole.
                                if (n == CellState.Destroyed && GetCause(x + dir.x, y, z + dir.z) == CauseVolume) continue;

                                StructurePiece cp = StructurePiece.CoreShaft;
                                bool exposed = n == CellState.Empty || n == CellState.Destroyed;
                                if (CoreTopBroken(x, y, z) || CoreBottomBroken(x, y, z)) cp = StructurePiece.CoreShaftBroken;
                                else if (exposed && Hash01(x, y, z, salt + 600) < collapse.coreBreachChance) cp = StructurePiece.CoreShaftBreached;

                                // Z-facing core walls stop short of X-facing ones so corners never overlap.
                                int trim = 0;
                                if (d >= 2)
                                {
                                    Vector3 right = rot * Vector3.right;
                                    int dr = right.x > 0.5f ? 0 : right.x < -0.5f ? 1 : right.z > 0.5f ? 2 : 3;
                                    int dl = dr ^ 1;
                                    if (HasCoreWall(x, y, z, dl)) trim |= 1;
                                    if (HasCoreWall(x, y, z, dr)) trim |= 2;
                                }
                                Add(o, cp, facePos, rot, dims, trim, chunk, x, y, z, salt);
                                continue;
                            }

                            if (n == CellState.Empty)
                            {
                                bool window = !mechFloor && !podium && Hash01(x, y, z, salt) < windowChance;
                                if (podium) window = Hash01(x, y, z, salt + 50) < windowChance * 0.4f;
                                Add(o, window ? StructurePiece.WallWindow : StructurePiece.WallSolid, facePos, rot, dims, 0, chunk, x, y, z, salt);
                                if (!window && Hash01(x, y, z, salt + 100) < pipeChance)
                                    Add(o, StructurePiece.PipeRun, facePos, rot, dims, 0, chunk, x, y, z, salt + 100);
                            }
                            else if (n == CellState.Destroyed)
                            {
                                Add(o, StructurePiece.WallBroken, facePos, rot, dims, 0, chunk, x, y, z, salt);
                                if (Hash01(x, y, z, salt + 200) < glassShardChance)
                                {
                                    Vector3 shardPos = facePos + dirV * (half * Hash01(x, y, z, salt + 201) * 0.6f);
                                    Add(o, StructurePiece.GlassShards, shardPos, Quaternion.identity, Vector3.one, 0, chunk, x, y, z, salt + 200);
                                }
                            }
                            else if (n == CellState.Solid && (d == 0 || d == 2))
                            {
                                // Interior partitions: only from the +X / +Z side so a face is never doubled.
                                if (Hash01(x, y, z, salt + 300) < interiorWallChance)
                                    Add(o, StructurePiece.InteriorWall, facePos, rot, dims, 0, chunk, x, y, z, salt + 300);
                            }
                        }

                        // ---- fake interior near the wounds ----
                        bool floorIntact = destroyedMask == 0 && below != CellState.Destroyed;
                        if (rim && floorIntact && !isCore && Hash01(x, y, z, 400) < rimDressingChance)
                            Add(o, StructurePiece.DebrisCluster, floorC, Quaternion.identity, cellSize, 0, chunk, x, y, z, 400);
                    }

                // ---- columns on every vertical cell edge that touches the building ----
                for (int iz = 0; iz <= dimZ; iz++)
                    for (int ix = 0; ix <= dimX; ix++)
                    {
                        int built = 0, dead = 0, cores = 0;
                        bool brokenCoreEnd = false;
                        for (int k = 0; k < 4; k++)
                        {
                            int cx2 = ix - 1 + (k & 1), cz2 = iz - 1 + (k >> 1);
                            CellState s = Get(cx2, y, cz2);
                            if (Built(s)) built++;
                            if (s == CellState.Destroyed) dead++;
                            if (s == CellState.Core)
                            {
                                cores++;
                                if (CoreTopBroken(cx2, y, cz2) || CoreBottomBroken(cx2, y, cz2)) brokenCoreEnd = true;
                            }
                        }
                        if (built == 0 || cores == 4) continue;
                        if (built == 4) continue; // fully interior: never seen, skip to save boxes/colliders

                        Vector3 pos = new Vector3((ix - dimX * 0.5f) * cellSize.x, y * cellSize.y, (iz - dimZ * 0.5f) * cellSize.z);
                        StructurePiece piece = dead > 0 || brokenCoreEnd ? StructurePiece.ColumnSnapped : StructurePiece.Column;
                        Add(o, piece, pos, Quaternion.identity, cellSize, 0, chunk, ix, y, iz, 500);
                    }
            }
        }

        bool CoreTopBroken(int x, int y, int z)
        {
            if (Get(x, y, z) != CellState.Core) return false;
            CellState above = Get(x, y + 1, z);
            if (above == CellState.Core || above == CellState.Solid) return false;
            return Hash01(x, y, z, 710) < collapse.coreEndBrokenChance;
        }

        bool CoreBottomBroken(int x, int y, int z)
        {
            if (Get(x, y, z) != CellState.Core) return false;
            if (Get(x, y - 1, z) == CellState.Core) return false;
            return Hash01(x, y, z, 700) < collapse.coreEndBrokenChance;
        }

        /// <summary>True if this core cell gets a wall on side d (i.e. that side isn't more shaft or a clean volume opening).</summary>
        bool HasCoreWall(int x, int y, int z, int d)
        {
            int nx = x + HorizDirs[d].x, nz = z + HorizDirs[d].z;
            CellState n = Get(nx, y, nz);
            if (n == CellState.Core) return false;
            if (n == CellState.Destroyed && GetCause(nx, y, nz) == CauseVolume) return false;
            return true;
        }

        void EmitDebris(List<PiecePlacement> o, List<CarveVolume> volumes)
        {
            if (debrisDensity <= 0f) return;
            int debrisChunk = Mathf.CeilToInt(dimY / (float)floorsPerChunk);
            float avgCell = (cellSize.x + cellSize.z) * 0.5f;

            for (int y = 0; y < dimY; y++)
                for (int z = 0; z < dimZ; z++)
                    for (int x = 0; x < dimX; x++)
                    {
                        if (Get(x, y, z) != CellState.Destroyed) continue;

                        Vector3 outward = Vector3.zero;
                        for (int d = 0; d < 4; d++)
                            if (Get(x + HorizDirs[d].x, y, z + HorizDirs[d].z) == CellState.Empty)
                                outward += new Vector3(HorizDirs[d].x, 0f, HorizDirs[d].z);
                        if (Get(x, y + 1, z) == CellState.Empty) outward += Vector3.up * 0.5f;    // out of bounds counts as space
                        if (Get(x, y - 1, z) == CellState.Empty) outward += Vector3.down * 0.5f;
                        if (outward == Vector3.zero) continue; // not open to space
                        if (Hash01(x, y, z, 600) >= debrisDensity) continue;
                        outward.Normalize();

                        var rng = new System.Random(StructureHash.Hash(x, y, z, seed + 601));
                        int n = rng.Next(1, 4);
                        for (int i = 0; i < n; i++)
                        {
                            float size = Rf(rng, debrisSize.x, debrisSize.y);
                            Vector3 jitter = new Vector3(Rf(rng, -0.5f, 0.5f), Rf(rng, -0.5f, 0.5f), Rf(rng, -0.5f, 0.5f)) * avgCell;
                            Vector3 pos = CellCenter(x, y, z) + outward * Rf(rng, 0.6f, 4f) * avgCell + jitter;
                            if (BlocksATunnel(pos, size, volumes)) continue;
                            if (!InOpenSpace(pos)) continue; // never float debris inside the building or its holes

                            PiecePlacement p = new PiecePlacement();
                            p.piece = StructurePiece.DebrisChunk;
                            p.position = pos;
                            p.rotation = Quaternion.identity;
                            p.dims = Vector3.one * size;
                            p.chunk = debrisChunk;
                            p.seed = StructureHash.Hash(x * 8 + i, y, z, seed + 602);
                            o.Add(p);
                        }
                    }
        }

        bool BlocksATunnel(Vector3 p, float size, List<CarveVolume> volumes)
        {
            for (int i = 0; i < volumes.Count; i++)
            {
                CarveVolume v = volumes[i];
                if (v.shape == CarveShape.Sphere) continue;
                float d = v.DistanceToAxis(p, out bool _);
                if (d < Mathf.Max(v.radius * 1.15f, tunnelClearRadius) + size) return true;
            }
            return false;
        }

        bool InOpenSpace(Vector3 p)
        {
            int x = Mathf.FloorToInt(p.x / cellSize.x + dimX * 0.5f);
            int y = Mathf.FloorToInt(p.y / cellSize.y);
            int z = Mathf.FloorToInt(p.z / cellSize.z + dimZ * 0.5f);
            return Get(x, y, z) == CellState.Empty; // outside the grid counts as Empty
        }

        void Add(List<PiecePlacement> o, StructurePiece piece, Vector3 pos, Quaternion rot, Vector3 dims, int mask, int chunk,
                 int x, int y, int z, int salt)
        {
            PiecePlacement p = new PiecePlacement();
            p.piece = piece;
            p.position = pos;
            p.rotation = rot;
            p.dims = dims;
            p.mask = mask;
            p.chunk = chunk;
            p.seed = StructureHash.Hash(x * 64 + salt, y, z, seed + (int)piece * 1013);
            o.Add(p);
        }

        float Hash01(int x, int y, int z, int salt)
        {
            return StructureHash.Hash01(x * 64 + salt, y, z, seed);
        }

        static float Rf(System.Random r, float a, float b) { return a + (float)r.NextDouble() * (b - a); }

        // =====================================================================
        // Output
        // =====================================================================

        void BuildOutput(List<PiecePlacement> placements, out int boxCount, out int colliderCount, out int vertCount, out int prefabCount)
        {
            boxCount = 0; colliderCount = 0; vertCount = 0; prefabCount = 0;
            HideFlags flags = persistGenerated ? HideFlags.None : HideFlags.DontSave;

            GameObject root = new GameObject(GeneratedRootName);
            root.hideFlags = flags;
            root.transform.SetParent(transform, false);

            int chunkCount = Mathf.CeilToInt(dimY / (float)floorsPerChunk) + 1; // +1 for floating debris
            var builders = new StructureMeshBuilder[chunkCount];
            var chunkGOs = new GameObject[chunkCount];
            var colliderGOs = new GameObject[chunkCount];
            Transform prefabRoot = null;
            var boxes = new List<BoxSpec>(64);
            bakeBoxes = new List<BoxSpec>[chunkCount];
            bakeChunkNames = new string[chunkCount];

            for (int i = 0; i < placements.Count; i++)
            {
                PiecePlacement p = placements[i];
                int ci = Mathf.Clamp(p.chunk, 0, chunkCount - 1);
                bool gray = true;

                if (kit != null && kit.TryGet(p.piece, p.seed, out GameObject prefab, out StructureKit.Entry entry))
                {
                    if (prefabRoot == null)
                    {
                        var pr = new GameObject("Prefabs");
                        pr.hideFlags = flags;
                        pr.transform.SetParent(root.transform, false);
                        prefabRoot = pr.transform;
                    }
                    GameObject inst = InstantiatePiece(prefab, prefabRoot);
                    inst.hideFlags = flags;
                    inst.transform.localPosition = p.position;
                    inst.transform.localRotation = p.rotation;
                    if (entry.scaleToFit)
                    {
                        Vector3 a = entry.authoredSize;
                        inst.transform.localScale = new Vector3(
                            a.x > 0f ? p.dims.x / a.x : 1f,
                            a.y > 0f ? p.dims.y / a.y : 1f,
                            a.z > 0f ? p.dims.z / a.z : 1f);
                    }
                    prefabCount++;
                    gray = entry.keepGraybox;
                }

                if (!gray) continue;

                if (builders[ci] == null)
                {
                    builders[ci] = new StructureMeshBuilder();
                    chunkGOs[ci] = new GameObject(ci == chunkCount - 1 ? "Debris" : "Chunk_" + ci.ToString("00"));
                    chunkGOs[ci].hideFlags = flags;
                    chunkGOs[ci].transform.SetParent(root.transform, false);
                    bakeBoxes[ci] = new List<BoxSpec>(1024);
                    bakeChunkNames[ci] = chunkGOs[ci].name;
                    colliderGOs[ci] = new GameObject("Colliders");
                    colliderGOs[ci].hideFlags = flags;
                    colliderGOs[ci].transform.SetParent(chunkGOs[ci].transform, false);
                }

                boxes.Clear();
                StructureGrayboxKit.Build(p, graybox, boxes);
                for (int b = 0; b < boxes.Count; b++)
                {
                    BoxSpec box = boxes[b];
                    Vector3 c = p.position + p.rotation * box.center;
                    Quaternion r = p.rotation * box.rotation;
                    builders[ci].AddBox(c, box.size, r, box.mat);
                    bakeBoxes[ci].Add(new BoxSpec(c, box.size, r, box.mat, box.collide));
                    if (box.collide)
                    {
                        AddCollider(colliderGOs[ci], c, box.size, r, flags);
                        colliderCount++;
                    }
                }
            }

            var used = new List<int>();
            for (int ci = 0; ci < chunkCount; ci++)
            {
                if (builders[ci] == null) continue;
                Mesh mesh = builders[ci].ToMesh("StructureChunk_" + ci, used);
                boxCount += builders[ci].BoxCount;
                if (mesh == null) continue;
                mesh.hideFlags = flags;
                generatedMeshes.Add(mesh);
                vertCount += mesh.vertexCount;

                var mf = chunkGOs[ci].AddComponent<MeshFilter>();
                mf.sharedMesh = mesh;
                var mr = chunkGOs[ci].AddComponent<MeshRenderer>();
                var mats = new Material[used.Count];
                for (int s = 0; s < used.Count; s++) mats[s] = GetMaterial(used[s]);
                mr.sharedMaterials = mats;
            }
        }

        static void AddCollider(GameObject holder, Vector3 c, Vector3 size, Quaternion r, HideFlags flags)
        {
            Vector3 ex = r * Vector3.right, ey = r * Vector3.up, ez = r * Vector3.forward;
            if (IsAxisAligned(ex) && IsAxisAligned(ey) && IsAxisAligned(ez))
            {
                // Axis aligned (or nearly): one more BoxCollider on the shared holder.
                Vector3 aabb = Abs(ex) * size.x + Abs(ey) * size.y + Abs(ez) * size.z;
                var bc = holder.AddComponent<BoxCollider>();
                bc.center = c;
                bc.size = aabb;
                bc.hideFlags = HideFlags.HideInInspector;
            }
            else
            {
                var go = new GameObject("RotatedCollider");
                go.hideFlags = flags;
                go.transform.SetParent(holder.transform, false);
                go.transform.localPosition = c;
                go.transform.localRotation = r;
                var bc = go.AddComponent<BoxCollider>();
                bc.size = size;
            }
        }

        static bool IsAxisAligned(Vector3 v)
        {
            v = Abs(v);
            return Mathf.Max(v.x, Mathf.Max(v.y, v.z)) > 0.985f;
        }

        static Vector3 Abs(Vector3 v) { return new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z)); }

        GameObject InstantiatePiece(GameObject prefab, Transform parent)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                var go = PrefabUtility.InstantiatePrefab(prefab, parent) as GameObject;
                if (go != null) return go;
            }
#endif
            return Instantiate(prefab, parent);
        }

        void ReleaseMeshes()
        {
            for (int i = 0; i < generatedMeshes.Count; i++)
            {
                Mesh m = generatedMeshes[i];
                if (m != null && !IsAsset(m)) DestroyImmediate(m);
            }
            generatedMeshes.Clear();
        }

        static bool IsAsset(UnityEngine.Object o)
        {
#if UNITY_EDITOR
            return AssetDatabase.Contains(o);
#else
            return false;
#endif
        }

        Material GetMaterial(int slot)
        {
            if (materials != null && slot < materials.Length && materials[slot] != null) return materials[slot];
            if (s_defaultMats == null) s_defaultMats = new Material[StructureMeshBuilder.MatCount];
            if (s_defaultMats[slot] == null)
            {
                s_defaultMats[slot] = CreateDefaultMaterial((StructureMat)slot);
                s_defaultMats[slot].hideFlags = HideFlags.DontSave;
            }
            return s_defaultMats[slot];
        }

        public static Material CreateDefaultMaterial(StructureMat m)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            var mat = new Material(sh);
            mat.name = "Structure_" + m;

            Color c = new Color(0.42f, 0.43f, 0.45f);
            float smooth = 0.15f, metal = 0f;
            Color emit = Color.black;
            switch (m)
            {
                case StructureMat.Metal: c = new Color(0.25f, 0.27f, 0.3f); smooth = 0.45f; metal = 0.7f; break;
                case StructureMat.Glass: c = new Color(0.06f, 0.09f, 0.13f); smooth = 0.9f; metal = 0.2f; break;
                case StructureMat.LitWindow: c = new Color(0.9f, 0.8f, 0.55f); emit = new Color(1f, 0.78f, 0.45f) * 2.5f; break;
                case StructureMat.Core: c = new Color(0.18f, 0.19f, 0.22f); smooth = 0.25f; break;
                case StructureMat.Accent: c = new Color(0.95f, 0.55f, 0.1f); emit = new Color(1f, 0.45f, 0.05f) * 1.5f; break;
            }

            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", c);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", c);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smooth);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smooth);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metal);
            if (emit != Color.black && mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emit);
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            return mat;
        }

        // =====================================================================
        // Validation
        // =====================================================================

        /// <summary>Sphere-casts a ship-sized sphere down the axis of every tunnel/capsule. Returns the number of blocked ones.</summary>
        public int ValidateFlyThrough(out string report)
        {
            Transform root = FindGeneratedRoot();
            if (root == null || cells == null) { report = "Generate first."; return -1; }

            Physics.SyncTransforms();
            var volumes = new List<CarveVolume>();
            CollectCarveVolumes(volumes);

            var sb = new System.Text.StringBuilder();
            int blocked = 0, checkedCount = 0;
            for (int i = 0; i < volumes.Count; i++)
            {
                CarveVolume v = volumes[i];
                if (v.shape == CarveShape.Sphere) continue;
                checkedCount++;
                Vector3 a = transform.TransformPoint(v.a);
                Vector3 b = transform.TransformPoint(v.b);
                Vector3 dir = b - a;
                float dist = dir.magnitude;
                if (dist < 0.01f) continue;
                dir /= dist;

                RaycastHit[] hits = Physics.SphereCastAll(a, validationShipRadius, dir, dist, ~0, QueryTriggerInteraction.Ignore);
                int mine = 0;
                float first = float.MaxValue;
                for (int h = 0; h < hits.Length; h++)
                {
                    if (!hits[h].collider.transform.IsChildOf(root)) continue;
                    mine++;
                    first = Mathf.Min(first, hits[h].distance);
                }
                if (mine == 0) sb.AppendLine("Tunnel " + checkedCount + ": clear");
                else
                {
                    blocked++;
                    sb.AppendLine(string.Format("Tunnel {0}: BLOCKED by {1} collider(s), first at {2:0}m along the axis", checkedCount, mine, first));
                }
            }
            if (checkedCount == 0) sb.AppendLine("No tunnels or capsules to check.");
            report = sb.ToString();
            return blocked;
        }
    }
}
