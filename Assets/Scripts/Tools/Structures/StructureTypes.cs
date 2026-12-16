using System;
using UnityEngine;

namespace GraviSling.Structures
{
    /// <summary>State of one cell in the building grid.</summary>
    public enum CellState : byte
    {
        Empty = 0,      // outside the building (space)
        Solid = 1,      // regular occupied floor space
        Core = 2,       // central shaft / spine
        Destroyed = 3   // was part of the building, carved away (holes, tunnels, erosion)
    }

    /// <summary>
    /// Every kind of piece the generator can place. The generator only ever says "put a WallWindow here";
    /// what that looks like comes from the graybox kit or from a prefab in a StructureKit asset.
    ///
    /// Pivot conventions (piece-local space, which is what prefab replacements must follow):
    ///  - Walls (WallSolid, WallWindow, WallBroken, InteriorWall, CoreShaft, CoreShaftBroken, PipeRun):
    ///      pivot at the center of the cell face, at mid height. Local +Z points OUT of the owning cell.
    ///      The wall body sits behind the face (local -Z). dims = (face width, cell height, cell depth).
    ///  - FloorSlab, FloorSlabBroken, DebrisCluster: pivot at the center of the cell floor. Slab occupies y 0..slabThickness.
    ///  - RoofCap, Antenna: pivot at the center of the cell top.
    ///  - Column, ColumnSnapped: pivot at the bottom of the vertical cell edge. dims.y = cell height.
    ///  - GlassShards, DebrisChunk: pivot at the cluster center.
    /// </summary>
    public enum StructurePiece
    {
        FloorSlab,
        FloorSlabBroken,
        RoofCap,
        WallSolid,
        WallWindow,
        WallBroken,
        InteriorWall,
        Column,
        ColumnSnapped,
        CoreShaft,
        CoreShaftBroken,
        PipeRun,
        Antenna,
        GlassShards,
        DebrisCluster,
        DebrisChunk,
        CoreShaftBreached,  // core wall with a ragged hole punched through it
        CoreCapBroken       // top (or bottom) of the core shaft, broken open like a smashed skylight
    }

    /// <summary>Material slots used by the graybox kit. Index into StructureGenerator.materials.</summary>
    public enum StructureMat
    {
        Concrete = 0,
        Metal = 1,
        Glass = 2,
        LitWindow = 3,
        Core = 4,
        Accent = 5
    }

    public enum BuildingArchetype
    {
        Tower,      // straight box (plus optional podium)
        Stepped,    // shrinks every N floors (classic setback skyscraper)
        Spire,      // stepped, then tapers down to the core near the top
        Arcology,   // wide and lower, with a hollow atrium you can fly down into
        Bundled     // Willis-style bundle of square tubes that stop at different heights; the center tube runs full height
    }

    public enum CarveShape
    {
        Sphere,     // impact crater / blast
        Capsule,    // rounded tunnel
        Tunnel      // straight cylinder with flat ends: guaranteed fly-through channel
    }

    /// <summary>One oriented box produced by the graybox kit, in piece-local space.</summary>
    public struct BoxSpec
    {
        public Vector3 center;
        public Vector3 size;
        public Quaternion rotation;
        public StructureMat mat;
        public bool collide;

        public BoxSpec(Vector3 center, Vector3 size, Quaternion rotation, StructureMat mat, bool collide)
        {
            this.center = center;
            this.size = size;
            this.rotation = rotation;
            this.mat = mat;
            this.collide = collide;
        }
    }

    /// <summary>One piece the generator decided to place, in generator-local space.</summary>
    public struct PiecePlacement
    {
        public StructurePiece piece;
        public Vector3 position;
        public Quaternion rotation;
        public Vector3 dims;
        /// <summary>Piece-specific flags. Slabs: bits 0..3 = +X,-X,+Z,-Z neighbor destroyed, bit 4 = cell below destroyed.
        /// RoofCap: bits 0..3 = that side is an open roof edge (parapet).</summary>
        public int mask;
        public int chunk;
        public int seed;
    }

    /// <summary>A carve volume in generator-local space.</summary>
    [Serializable]
    public struct CarveVolume
    {
        public CarveShape shape;
        public Vector3 a;           // start of axis (sphere: center)
        public Vector3 b;           // end of axis (sphere: same as a)
        public float radius;
        public float jaggedness;    // 0..0.5, random +- radius per cell for ragged rims
        public bool guaranteeClearance;

        public float DistanceToAxis(Vector3 p, out bool withinCaps)
        {
            withinCaps = true;
            if (shape == CarveShape.Sphere) return Vector3.Distance(p, a);

            Vector3 ab = b - a;
            float len2 = ab.sqrMagnitude;
            if (len2 < 1e-6f) return Vector3.Distance(p, a);

            float t = Vector3.Dot(p - a, ab) / len2;
            if (shape == CarveShape.Tunnel && (t < 0f || t > 1f))
            {
                withinCaps = false;
            }
            t = Mathf.Clamp01(t);
            return Vector3.Distance(p, a + ab * t);
        }
    }

    [Serializable]
    public class BuildingShape
    {
        public BuildingArchetype archetype = BuildingArchetype.Stepped;

        [Tooltip("Footprint of the main tower in cells (X and Z), not counting the podium.")]
        [Min(1)] public int footprintX = 8;
        [Min(1)] public int footprintZ = 8;
        [Min(1)] public int floors = 40;

        [Tooltip("Extra cells added around the tower for the bottom podium floors.")]
        [Min(0)] public int podiumExtra = 1;
        [Min(0)] public int podiumFloors = 4;

        [Tooltip("Stepped/Spire: shrink the footprint by Setback Amount every N floors above the podium. 0 = never.")]
        [Min(0)] public int setbackEvery = 12;
        [Min(0)] public int setbackAmount = 1;
        [Tooltip("Setbacks never shrink the footprint below this many cells.")]
        [Min(1)] public int minFootprint = 2;

        [Tooltip("Spire: number of top floors that taper toward the core.")]
        [Min(0)] public int spireFloors = 10;

        [Tooltip("Stepped/Spire: 0 = every side steps in evenly. Higher = sides retreat unevenly (some stay flush, some jump back 2x), " +
                 "so the tower drifts off-center while the core stays wrapped in floors.")]
        [Range(0f, 1f)] public float setbackAsymmetry = 0.55f;
        [Tooltip("Uneven setbacks never eat closer than this many cells to the core.")]
        [Min(0)] public int coreMargin = 1;

        [Tooltip("Bundled: tubes across X and Z. Footprint divisible by these looks best (e.g. 9 with 3).")]
        [Min(1)] public int tubesX = 3;
        [Min(1)] public int tubesZ = 3;
        [Tooltip("Bundled: shortest outer tube as a fraction of the floor count.")]
        [Range(0.1f, 1f)] public float minTubeHeight = 0.4f;

        [Tooltip("Arcology: radius (in cells) of the hollow atrium. Disables the core.")]
        [Min(0)] public int atriumRadius = 2;

        public bool coreShaft = true;
        public bool antenna = true;
    }

    [Serializable]
    public class CollapseSettings
    {
        [Tooltip("Broken crown: how much of the top of each cell column crumbles away (0 = clean roofline).")]
        [Range(0f, 1f)] public float crownDamage = 0.75f;
        [Tooltip("Most floors the crown can lose.")]
        [Min(0)] public int crownDepth = 7;
        [Tooltip("Lower roofs (setback terraces) get this fraction of the crown damage.")]
        [Range(0f, 1f)] public float terraceDamage = 0.4f;

        [Tooltip("Torn-off base: how much of the bottom crumbles away, like it was ripped from its foundations.")]
        [Range(0f, 1f)] public float baseDamage = 0.6f;
        [Min(0)] public int baseDepth = 5;

        [Tooltip("The core spine survives collapse better than the floors around it (fraction of the damage it takes).")]
        [Range(0f, 1f)] public float coreToughness = 0.65f;

        [Tooltip("Chance an exposed core wall has a hole punched through it.")]
        [Range(0f, 1f)] public float coreBreachChance = 0.3f;
        [Tooltip("Chance the open top/bottom of the core shaft is broken open instead of capped.")]
        [Range(0f, 1f)] public float coreEndBrokenChance = 0.75f;

        [Tooltip("Chance a roof cell gets a skylight.")]
        [Range(0f, 1f)] public float skylightChance = 0.25f;
        [Tooltip("Chance a skylight is smashed (higher next to damage).")]
        [Range(0f, 1f)] public float brokenSkylightChance = 0.5f;
    }

    [Serializable]
    public class GrayboxSettings
    {
        [Min(0.05f)] public float wallThickness = 0.8f;
        [Min(0.05f)] public float slabThickness = 1.2f;
        [Min(0.1f)] public float columnSize = 1.8f;
        [Range(0f, 1f)] public float windowLitChance = 0.18f;
        [Tooltip("Chance a window pane is missing (blown out). Scales up near damage.")]
        [Range(0f, 1f)] public float missingGlassChance = 0.06f;
        [Min(0f)] public float rebarLength = 2.5f;
    }

    /// <summary>Anything that damage volumes can carve (tower generator, asteroid generator...).</summary>
    public interface ICarveHost
    {
        void RequestEditorRebuild(bool force = false);
    }

    public static class StructureHash
    {
        public static int Hash(int x, int y, int z, int seed)
        {
            unchecked
            {
                uint h = (uint)seed * 0x9E3779B1u;
                h ^= (uint)x * 0x85EBCA6Bu; h = (h << 13) | (h >> 19);
                h ^= (uint)y * 0xC2B2AE35u; h = (h << 13) | (h >> 19);
                h ^= (uint)z * 0x27D4EB2Fu;
                h ^= h >> 16; h *= 0x7FEB352Du;
                h ^= h >> 15; h *= 0x846CA68Bu;
                h ^= h >> 16;
                return (int)(h & 0x7FFFFFFF);
            }
        }

        public static float Hash01(int x, int y, int z, int seed)
        {
            return (Hash(x, y, z, seed) & 0xFFFFFF) / 16777216f;
        }
    }
}
