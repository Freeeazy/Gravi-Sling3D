using System.Collections.Generic;
using UnityEngine;

namespace GraviSling.Structures
{
    /// <summary>
    /// Procedural placeholder ("graybox") versions of every StructurePiece, built from plain boxes.
    /// Each piece is described as a list of oriented boxes in piece-local space (see StructurePiece for pivots).
    /// Swap any piece for real art later with a StructureKit asset; the generator doesn't change.
    /// </summary>
    public static class StructureGrayboxKit
    {
        static readonly Quaternion I = Quaternion.identity;

        public static void Build(PiecePlacement p, GrayboxSettings s, List<BoxSpec> o)
        {
            var rng = new System.Random(p.seed);
            switch (p.piece)
            {
                case StructurePiece.FloorSlab: FloorSlab(p, s, o, rng); break;
                case StructurePiece.FloorSlabBroken: FloorSlabBroken(p, s, o, rng); break;
                case StructurePiece.RoofCap: RoofCap(p, s, o, rng); break;
                case StructurePiece.WallSolid: WallSolid(p, s, o, rng); break;
                case StructurePiece.WallWindow: WallWindow(p, s, o, rng); break;
                case StructurePiece.WallBroken: WallBroken(p, s, o, rng, StructureMat.Concrete, s.wallThickness, false); break;
                case StructurePiece.InteriorWall: InteriorWall(p, s, o, rng); break;
                case StructurePiece.Column: Column(p, s, o); break;
                case StructurePiece.ColumnSnapped: ColumnSnapped(p, s, o, rng); break;
                case StructurePiece.CoreShaft: CoreShaft(p, s, o, rng); break;
                case StructurePiece.CoreShaftBroken: WallBroken(p, s, o, rng, StructureMat.Core, s.wallThickness * 2f, true); break;
                case StructurePiece.PipeRun: PipeRun(p, s, o, rng); break;
                case StructurePiece.Antenna: Antenna(p, s, o, rng); break;
                case StructurePiece.GlassShards: GlassShards(p, o, rng); break;
                case StructurePiece.DebrisCluster: DebrisCluster(p, s, o, rng); break;
                case StructurePiece.DebrisChunk: DebrisChunk(p, s, o, rng); break;
                case StructurePiece.CoreShaftBreached: CoreShaftBreached(p, s, o, rng); break;
                case StructurePiece.CoreCapBroken: CoreCapBroken(p, s, o, rng); break;
            }
        }

        // ---------- helpers ----------

        static float R(System.Random r, float a, float b) { return a + (float)r.NextDouble() * (b - a); }
        static bool Chance(System.Random r, float p) { return r.NextDouble() < p; }

        static void Box(List<BoxSpec> o, Vector3 c, Vector3 size, StructureMat m, bool collide)
        {
            o.Add(new BoxSpec(c, size, I, m, collide));
        }

        static void BoxR(List<BoxSpec> o, Vector3 c, Vector3 size, Quaternion r, StructureMat m, bool collide)
        {
            o.Add(new BoxSpec(c, size, r, m, collide));
        }

        /// <summary>Box spanning y0..y1 and z0..z1 (piece-local), centered on x with width w.</summary>
        static void Span(List<BoxSpec> o, float x, float w, float y0, float y1, float z0, float z1, StructureMat m, bool collide)
        {
            if (y1 - y0 < 0.01f || w < 0.01f) return;
            Box(o, new Vector3(x, (y0 + y1) * 0.5f, (z0 + z1) * 0.5f), new Vector3(w, y1 - y0, Mathf.Abs(z1 - z0)), m, collide);
        }

        /// <summary>A thin bar from 'start' going along 'dir' for 'len' meters.</summary>
        static void Bar(List<BoxSpec> o, Vector3 start, Vector3 dir, float len, float thick, StructureMat m)
        {
            if (dir.sqrMagnitude < 1e-6f || len < 0.05f) return;
            dir.Normalize();
            Vector3 up = Mathf.Abs(Vector3.Dot(dir, Vector3.up)) > 0.95f ? Vector3.forward : Vector3.up;
            BoxR(o, start + dir * (len * 0.5f), new Vector3(thick, thick, len), Quaternion.LookRotation(dir, up), m, false);
        }

        // Wall frame: width along local X, height along Y (origin at mid height), outward is +Z, body sits at z in [-t, 0].
        static void WallFrame(PiecePlacement p, GrayboxSettings s, out float w, out float y0, out float y1)
        {
            float h = p.dims.y;
            // Facade walls stop at the column faces instead of running into them, so no faces overlap (no z-fighting).
            w = Mathf.Max(0.5f, p.dims.x - s.columnSize);
            y0 = -h * 0.5f + s.slabThickness; // stand on the slab
            y1 = h * 0.5f;
        }

        // ---------- slabs ----------

        static void FloorSlab(PiecePlacement p, GrayboxSettings s, List<BoxSpec> o, System.Random rng)
        {
            float t = s.slabThickness;
            Box(o, new Vector3(0f, t * 0.5f, 0f), new Vector3(p.dims.x, t, p.dims.z), StructureMat.Concrete, true);

            // Two ceiling beams hanging under the slab (visible from the floor below).
            float beamH = Mathf.Min(0.9f, p.dims.y * 0.06f);
            for (int i = -1; i <= 1; i += 2)
            {
                Box(o, new Vector3(0f, -beamH * 0.5f, i * p.dims.z * 0.25f), new Vector3(p.dims.x, beamH, 0.6f), StructureMat.Metal, false);
            }
        }

        static void FloorSlabBroken(PiecePlacement p, GrayboxSettings s, List<BoxSpec> o, System.Random rng)
        {
            const int n = 4;
            float t = s.slabThickness;
            float tx = p.dims.x / n;
            float tz = p.dims.z / n;
            bool belowDestroyed = (p.mask & 16) != 0;

            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++)
                {
                    int d = 99; // distance (in tiles) to the nearest broken edge
                    Vector3 edgeDir = Vector3.zero;
                    if ((p.mask & 1) != 0 && n - 1 - i < d) { d = n - 1 - i; edgeDir = Vector3.right; }
                    if ((p.mask & 2) != 0 && i < d) { d = i; edgeDir = Vector3.left; }
                    if ((p.mask & 4) != 0 && n - 1 - j < d) { d = n - 1 - j; edgeDir = Vector3.forward; }
                    if ((p.mask & 8) != 0 && j < d) { d = j; edgeDir = Vector3.back; }

                    float removeChance = d == 0 ? 0.6f : d == 1 ? 0.25f : 0.03f;
                    if (belowDestroyed) removeChance = Mathf.Max(removeChance, 0.12f);
                    if (Chance(rng, removeChance)) continue;

                    Vector3 c = new Vector3(-p.dims.x * 0.5f + tx * (i + 0.5f), t * 0.5f, -p.dims.z * 0.5f + tz * (j + 0.5f));
                    if (d == 0)
                    {
                        // Edge tile stays on the grid; rebar pokes out toward the hole.
                        Box(o, c, new Vector3(tx, t, tz), StructureMat.Concrete, true);

                        int bars = rng.Next(1, 4);
                        for (int b = 0; b < bars; b++)
                        {
                            Vector3 start = c + edgeDir * (Mathf.Abs(edgeDir.x) > 0 ? tx : tz) * 0.4f
                                            + Vector3.Cross(edgeDir, Vector3.up) * R(rng, -0.4f, 0.4f) * tx;
                            Vector3 dir = edgeDir + new Vector3(R(rng, -0.3f, 0.3f), R(rng, -0.5f, 0.2f), R(rng, -0.3f, 0.3f));
                            Bar(o, start, dir, s.rebarLength * R(rng, 0.4f, 1f), 0.14f, StructureMat.Metal);
                        }
                    }
                    else
                    {
                        Box(o, c, new Vector3(tx, t, tz), StructureMat.Concrete, true);
                    }
                }
            }

            if (belowDestroyed)
            {
                // Cables and torn ducts hanging into the void below.
                int hang = rng.Next(2, 6);
                for (int k = 0; k < hang; k++)
                {
                    Vector3 start = new Vector3(R(rng, -0.45f, 0.45f) * p.dims.x, 0f, R(rng, -0.45f, 0.45f) * p.dims.z);
                    Vector3 dir = new Vector3(R(rng, -0.25f, 0.25f), -1f, R(rng, -0.25f, 0.25f));
                    Bar(o, start, dir, R(rng, 1f, Mathf.Max(1.5f, p.dims.y * 0.3f)), Chance(rng, 0.3f) ? 0.5f : 0.12f, StructureMat.Metal);
                }
            }
        }

        static void RoofCap(PiecePlacement p, GrayboxSettings s, List<BoxSpec> o, System.Random rng)
        {
            float t = s.slabThickness;
            bool skylight = (p.mask & 32) != 0;
            bool smashed = (p.mask & 64) != 0;
            float hx = p.dims.x * 0.5f, hz = p.dims.z * 0.5f;

            if (!skylight)
            {
                // Roof sits from -t to +0.1 so it covers the wall tops below.
                Span(o, 0f, p.dims.x, -t, 0.1f, -hz, hz, StructureMat.Concrete, true);
            }
            else
            {
                // Roof frame around a central opening.
                float ox = p.dims.x * 0.25f, oz = p.dims.z * 0.25f;
                float side = hx - ox;
                Span(o, -hx + side * 0.5f, side, -t, 0.1f, -hz, hz, StructureMat.Concrete, true);
                Span(o, hx - side * 0.5f, side, -t, 0.1f, -hz, hz, StructureMat.Concrete, true);
                Span(o, 0f, ox * 2f, -t, 0.1f, oz, hz, StructureMat.Concrete, true);
                Span(o, 0f, ox * 2f, -t, 0.1f, -hz, -oz, StructureMat.Concrete, true);
                // Raised curb around the opening.
                Span(o, 0f, ox * 2f + 0.6f, 0.1f, 0.7f, oz, oz + 0.3f, StructureMat.Metal, true);
                Span(o, 0f, ox * 2f + 0.6f, 0.1f, 0.7f, -oz - 0.3f, -oz, StructureMat.Metal, true);
                Span(o, -ox - 0.15f, 0.3f, 0.1f, 0.7f, -oz, oz, StructureMat.Metal, true);
                Span(o, ox + 0.15f, 0.3f, 0.1f, 0.7f, -oz, oz, StructureMat.Metal, true);

                if (!smashed)
                {
                    Span(o, 0f, ox * 2f, 0.55f, 0.65f, -oz, oz, StructureMat.Glass, true);
                    Span(o, 0f, 0.25f, 0.65f, 0.85f, -oz, oz, StructureMat.Metal, false);
                    Box(o, new Vector3(0f, 0.75f, 0f), new Vector3(ox * 2f, 0.2f, 0.25f), StructureMat.Metal, false);
                }
                else
                {
                    // Jagged glass teeth left in the frame, the rest fallen through.
                    int teeth = rng.Next(4, 9);
                    for (int i = 0; i < teeth; i++)
                    {
                        int edge = rng.Next(4);
                        float along = R(rng, -0.9f, 0.9f);
                        Vector3 c = edge == 0 ? new Vector3(-ox, 0.6f, along * oz) : edge == 1 ? new Vector3(ox, 0.6f, along * oz)
                                  : edge == 2 ? new Vector3(along * ox, 0.6f, -oz) : new Vector3(along * ox, 0.6f, oz);
                        Quaternion r = Quaternion.Euler(R(rng, -40f, 40f), R(rng, 0f, 360f), R(rng, -40f, 40f));
                        BoxR(o, c, new Vector3(R(rng, 1f, 3f), 0.08f, R(rng, 0.6f, 2f)), r, StructureMat.Glass, false);
                    }
                    // Bent mullion hanging into the room.
                    Bar(o, new Vector3(R(rng, -ox, ox), 0.7f, -oz), new Vector3(R(rng, -0.3f, 0.3f), -0.6f, 1f), oz * 1.4f, 0.25f, StructureMat.Metal);
                }
            }

            // Parapets on open edges.
            const float ph = 1.5f, pt = 0.5f;
            if ((p.mask & 1) != 0) Box(o, new Vector3(p.dims.x * 0.5f - pt * 0.5f, ph * 0.5f, 0f), new Vector3(pt, ph, p.dims.z), StructureMat.Concrete, true);
            if ((p.mask & 2) != 0) Box(o, new Vector3(-p.dims.x * 0.5f + pt * 0.5f, ph * 0.5f, 0f), new Vector3(pt, ph, p.dims.z), StructureMat.Concrete, true);
            if ((p.mask & 4) != 0) Box(o, new Vector3(0f, ph * 0.5f, p.dims.z * 0.5f - pt * 0.5f), new Vector3(p.dims.x, ph, pt), StructureMat.Concrete, true);
            if ((p.mask & 8) != 0) Box(o, new Vector3(0f, ph * 0.5f, -p.dims.z * 0.5f + pt * 0.5f), new Vector3(p.dims.x, ph, pt), StructureMat.Concrete, true);

            // Rooftop machinery.
            int mech = rng.Next(0, 3);
            for (int k = 0; k < mech; k++)
            {
                Vector3 size = new Vector3(R(rng, 2f, 6f), R(rng, 1.5f, 4f), R(rng, 2f, 6f));
                Vector3 c = new Vector3(R(rng, -0.3f, 0.3f) * p.dims.x, size.y * 0.5f, R(rng, -0.3f, 0.3f) * p.dims.z);
                Box(o, c, size, StructureMat.Metal, true);
                if (Chance(rng, 0.3f))
                    Box(o, c + Vector3.up * (size.y * 0.5f + 0.1f), new Vector3(size.x * 0.6f, 0.2f, 0.4f), StructureMat.Accent, false);
            }
        }

        // ---------- walls ----------

        static void WallSolid(PiecePlacement p, GrayboxSettings s, List<BoxSpec> o, System.Random rng)
        {
            WallFrame(p, s, out float w, out float y0, out float y1);
            float t = s.wallThickness;
            Span(o, 0f, w, y0, y1, -t, 0f, StructureMat.Concrete, true);

            // Horizontal trim band, sometimes a warning stripe.
            float bandY = y0 + (y1 - y0) * 0.25f;
            Span(o, 0f, w, bandY, bandY + 0.5f, 0f, 0.18f, Chance(rng, 0.12f) ? StructureMat.Accent : StructureMat.Metal, false);

            // Occasional vent grille.
            if (Chance(rng, 0.3f))
            {
                float vw = w * R(rng, 0.15f, 0.35f);
                float vx = R(rng, -0.3f, 0.3f) * w;
                float vy = y0 + (y1 - y0) * R(rng, 0.45f, 0.7f);
                Span(o, vx, vw, vy, vy + (y1 - y0) * 0.2f, 0f, 0.12f, StructureMat.Metal, false);
            }
        }

        static void WallWindow(PiecePlacement p, GrayboxSettings s, List<BoxSpec> o, System.Random rng)
        {
            WallFrame(p, s, out float w, out float y0, out float y1);
            float t = s.wallThickness;
            float H = y1 - y0;
            float sill = y0 + H * 0.28f;
            float head = y1 - H * 0.1f;

            Span(o, 0f, w, y0, sill, -t, 0f, StructureMat.Concrete, true);   // spandrel
            Span(o, 0f, w, head, y1, -t, 0f, StructureMat.Concrete, true);   // header

            int bays = Mathf.Max(1, Mathf.RoundToInt(w / 5f));
            float bw = w / bays;
            bool litFloor = Chance(rng, s.windowLitChance * 2f); // lights tend to come in runs
            for (int i = 0; i < bays; i++)
            {
                float x = -w * 0.5f + bw * (i + 0.5f);
                if (Chance(rng, s.missingGlassChance)) continue;
                bool lit = litFloor ? Chance(rng, 0.7f) : Chance(rng, s.windowLitChance * 0.3f);
                Span(o, x, bw, sill, head, -t * 0.5f - 0.06f, -t * 0.5f + 0.06f, lit ? StructureMat.LitWindow : StructureMat.Glass, true);
            }

            for (int i = 1; i < bays; i++)
            {
                float x = -w * 0.5f + bw * i;
                Span(o, x, 0.35f, sill, head, -t, 0.2f, StructureMat.Metal, false); // mullions
            }
        }

        static void WallBroken(PiecePlacement p, GrayboxSettings s, List<BoxSpec> o, System.Random rng, StructureMat mat, float t, bool core)
        {
            WallFrame(p, s, out float w, out float y0, out float y1);
            float xMin = -w * 0.5f, xMax = w * 0.5f;
            if (core)
            {
                CoreBounds(p, t, out xMin, out xMax);
                w = xMax - xMin;
                y0 = -p.dims.y * 0.5f;
            }
            float H = y1 - y0;
            int segs = Mathf.Max(3, Mathf.RoundToInt(w / 3f));
            float sw = w / segs;

            for (int i = 0; i < segs; i++)
            {
                float x = xMin + sw * (i + 0.5f);
                float r = (float)rng.NextDouble();
                float hb = H * 0.6f * r * r; // mostly low stumps
                if (hb > 0.3f)
                {
                    Span(o, x, sw, y0, y0 + hb, -t, 0f, mat, true);
                    if (hb > 0.6f)
                    {
                        int bars = rng.Next(0, 3);
                        for (int b = 0; b < bars; b++)
                        {
                            Vector3 start = new Vector3(x + R(rng, -0.4f, 0.4f) * sw, y0 + hb, -t * 0.5f);
                            Vector3 dir = new Vector3(R(rng, -0.3f, 0.3f), 1f, R(rng, 0.1f, 0.9f)); // lean out toward the hole
                            Bar(o, start, dir, s.rebarLength * R(rng, 0.4f, 1f), 0.14f, StructureMat.Metal);
                        }
                    }
                }

                if (Chance(rng, 0.45f))
                {
                    float ht = H * R(rng, 0.05f, 0.3f); // remnant hanging from the slab above
                    Span(o, x, sw, y1 - ht, y1, -t, 0f, mat, true);
                }
            }
        }

        static void InteriorWall(PiecePlacement p, GrayboxSettings s, List<BoxSpec> o, System.Random rng)
        {
            WallFrame(p, s, out float w, out float y0, out float y1);
            w = p.dims.x; // interior edges have no columns, so run the full width
            float t = s.wallThickness * 0.5f;
            if (Chance(rng, 0.5f))
            {
                Span(o, 0f, w, y0, y1, -t * 0.5f, t * 0.5f, StructureMat.Concrete, true);
            }
            else
            {
                float gap = w * 0.3f;
                float side = (w - gap) * 0.5f;
                Span(o, -w * 0.5f + side * 0.5f, side, y0, y1, -t * 0.5f, t * 0.5f, StructureMat.Concrete, true);
                Span(o, w * 0.5f - side * 0.5f, side, y0, y1, -t * 0.5f, t * 0.5f, StructureMat.Concrete, true);
                Span(o, 0f, gap, y1 - (y1 - y0) * 0.2f, y1, -t * 0.5f, t * 0.5f, StructureMat.Concrete, true);
            }
        }

        static void CoreShaft(PiecePlacement p, GrayboxSettings s, List<BoxSpec> o, System.Random rng)
        {
            float h = p.dims.y;
            float t = s.wallThickness * 2f;
            CoreBounds(p, t, out float xMin, out float xMax);
            float w = xMax - xMin;
            // Core walls run the full cell height (no slab inside the shaft).
            Span(o, (xMin + xMax) * 0.5f, w, -h * 0.5f, h * 0.5f, -t, 0f, StructureMat.Core, true);

            // Elevator rails on the shaft side.
            Span(o, -w * 0.25f, 0.4f, -h * 0.5f, h * 0.5f, -t - 0.3f, -t, StructureMat.Metal, false);
            Span(o, w * 0.25f, 0.4f, -h * 0.5f, h * 0.5f, -t - 0.3f, -t, StructureMat.Metal, false);

            // Vertical light strip on the outside now and then.
            if (Chance(rng, 0.35f))
                Span(o, R(rng, -0.3f, 0.3f) * w, 0.3f, -h * 0.5f, h * 0.5f, 0f, 0.1f, StructureMat.LitWindow, false);
        }

        /// <summary>Core wall (full height, double thick) with a ragged hole punched through it.</summary>
        static void CoreShaftBreached(PiecePlacement p, GrayboxSettings s, List<BoxSpec> o, System.Random rng)
        {
            float h = p.dims.y, t = s.wallThickness * 2f;
            CoreBounds(p, t, out float xMin, out float xMax);
            float w = xMax - xMin;
            const int nx = 7, ny = 6;
            float bw = w / nx, bh = h / ny;
            float hx = (xMin + xMax) * 0.5f + R(rng, -0.12f, 0.12f) * w, hy = R(rng, -0.1f, 0.1f) * h;
            float rx = R(rng, 0.28f, 0.42f) * w, ry = R(rng, 0.3f, 0.42f) * h;

            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                {
                    float bx = xMin + bw * (i + 0.5f);
                    float by = -h * 0.5f + bh * (j + 0.5f);
                    float ex = (bx - hx) / rx, ey = (by - hy) / ry;
                    float e = ex * ex + ey * ey + R(rng, -0.35f, 0.35f);
                    if (e < 1f) continue; // the hole

                    if (e < 1.9f)
                    {
                        // Rim block: stays on the grid, just chipped thinner; rebar curls into the hole.
                        float depth = t * R(rng, 0.4f, 1f);
                        Vector3 toHole = new Vector3(hx - bx, hy - by, 0f).normalized;
                        Vector3 c = new Vector3(bx, by, -depth * 0.5f);
                        Span(o, bx, bw, by - bh * 0.5f, by + bh * 0.5f, -depth, 0f, StructureMat.Core, true);
                        if (Chance(rng, 0.45f))
                        {
                            Vector3 dir = toHole + new Vector3(0f, 0f, R(rng, 0.1f, 0.7f)) + new Vector3(R(rng, -0.3f, 0.3f), R(rng, -0.3f, 0.3f), 0f);
                            Bar(o, c + toHole * bw * 0.4f, dir, s.rebarLength * R(rng, 0.5f, 1.1f), 0.14f, StructureMat.Metal);
                        }
                    }
                    else
                    {
                        Span(o, bx, bw, by - bh * 0.5f, by + bh * 0.5f, -t, 0f, StructureMat.Core, true);
                    }
                }

            // A sparking cable or two across the hole.
            if (Chance(rng, 0.5f))
                Bar(o, new Vector3(hx - rx, hy + ry * 0.6f, -t * 0.5f), new Vector3(1f, R(rng, -0.8f, -0.2f), 0f), rx * 1.3f, 0.18f, StructureMat.Accent);
        }

        /// <summary>End of the core shaft broken open: a ragged ring of slab around an open hole, rebar, shards.
        /// mask bits 0..3 = sides that face more of the shaft (broken away), bit 4 = bottom end (things hang down).</summary>
        static void CoreCapBroken(PiecePlacement p, GrayboxSettings s, List<BoxSpec> o, System.Random rng)
        {
            // Intentionally empty in graybox: the shaft end is simply open (the ragged core walls and snapped
            // columns around it sell the damage). Kept as a piece so an art kit can drop a prefab here later.
        }

        /// <summary>Core wall extent along local X. mask bit 0 / bit 1: trim the -X / +X end by the wall thickness
        /// so perpendicular core walls meet at a corner without overlapping.</summary>
        static void CoreBounds(PiecePlacement p, float t, out float xMin, out float xMax)
        {
            xMin = -p.dims.x * 0.5f + ((p.mask & 1) != 0 ? t : 0f);
            xMax = p.dims.x * 0.5f - ((p.mask & 2) != 0 ? t : 0f);
        }

        // ---------- columns ----------

        static void Column(PiecePlacement p, GrayboxSettings s, List<BoxSpec> o)
        {
            float c = s.columnSize;
            Box(o, new Vector3(0f, p.dims.y * 0.5f, 0f), new Vector3(c, p.dims.y, c), StructureMat.Concrete, true);
        }

        static void ColumnSnapped(PiecePlacement p, GrayboxSettings s, List<BoxSpec> o, System.Random rng)
        {
            float c = s.columnSize;
            float h = p.dims.y;
            float low = h * R(rng, 0.1f, 0.5f);
            Box(o, new Vector3(0f, low * 0.5f, 0f), new Vector3(c, low, c), StructureMat.Concrete, true);

            int bars = rng.Next(2, 5);
            for (int b = 0; b < bars; b++)
            {
                Vector3 start = new Vector3(R(rng, -0.35f, 0.35f) * c, low, R(rng, -0.35f, 0.35f) * c);
                Vector3 dir = new Vector3(R(rng, -0.6f, 0.6f), 1f, R(rng, -0.6f, 0.6f));
                Bar(o, start, dir, s.rebarLength * R(rng, 0.5f, 1.2f), 0.14f, StructureMat.Metal);
            }

            if (Chance(rng, 0.5f))
            {
                float top = h * R(rng, 0.1f, 0.3f);
                Box(o, new Vector3(0f, h - top * 0.5f, 0f), new Vector3(c, top, c), StructureMat.Concrete, true);
            }
        }

        // ---------- dressing ----------

        static void PipeRun(PiecePlacement p, GrayboxSettings s, List<BoxSpec> o, System.Random rng)
        {
            float h = p.dims.y;
            int pipes = rng.Next(1, 4);
            float x = R(rng, -0.35f, 0.35f) * p.dims.x;
            float d = R(rng, 0.4f, 0.9f);
            for (int i = 0; i < pipes; i++)
            {
                Span(o, x + i * (d + 0.25f), d, -h * 0.5f, h * 0.5f, 0.1f, 0.1f + d, StructureMat.Metal, false);
            }
        }

        static void Antenna(PiecePlacement p, GrayboxSettings s, List<BoxSpec> o, System.Random rng)
        {
            float H = p.dims.y;
            Box(o, new Vector3(0f, H * 0.5f, 0f), new Vector3(1.4f, H, 1.4f), StructureMat.Metal, false); // floating debris now: no collider
            int bars = 5;
            for (int i = 1; i <= bars; i++)
            {
                float y = H * i / (bars + 1f);
                float len = Mathf.Lerp(10f, 3f, i / (float)bars);
                bool alongX = (i % 2) == 0;
                Box(o, new Vector3(0f, y, 0f), alongX ? new Vector3(len, 0.4f, 0.4f) : new Vector3(0.4f, 0.4f, len), StructureMat.Metal, false);
            }
            Box(o, new Vector3(0f, H + 0.5f, 0f), new Vector3(1.2f, 1.2f, 1.2f), StructureMat.Accent, false); // beacon
        }

        static void GlassShards(PiecePlacement p, List<BoxSpec> o, System.Random rng)
        {
            int n = rng.Next(3, 8);
            for (int i = 0; i < n; i++)
            {
                Vector3 c = new Vector3(R(rng, -3f, 3f), R(rng, -3f, 3f), R(rng, -3f, 3f));
                Quaternion r = Quaternion.Euler(R(rng, 0f, 360f), R(rng, 0f, 360f), R(rng, 0f, 360f));
                BoxR(o, c, new Vector3(R(rng, 0.5f, 2.5f), R(rng, 0.5f, 3f), 0.08f), r, StructureMat.Glass, false);
            }
        }

        static void DebrisCluster(PiecePlacement p, GrayboxSettings s, List<BoxSpec> o, System.Random rng)
        {
            // Fake "office": desk blocks, server racks, crates, only placed near hole rims.
            float floorY = s.slabThickness;
            int n = rng.Next(2, 6);
            for (int i = 0; i < n; i++)
            {
                Vector3 size;
                StructureMat mat = StructureMat.Metal;
                int kind = rng.Next(0, 3);
                if (kind == 0) size = new Vector3(R(rng, 1.6f, 3f), 0.8f, R(rng, 0.8f, 1.4f));           // desk block
                else if (kind == 1) { size = new Vector3(0.8f, R(rng, 1.8f, 2.4f), 1.2f); }               // server rack
                else { size = Vector3.one * R(rng, 0.8f, 1.8f); mat = StructureMat.Concrete; }           // crate / rubble

                Vector3 c = new Vector3(R(rng, -0.4f, 0.4f) * p.dims.x, floorY + size.y * 0.5f, R(rng, -0.4f, 0.4f) * p.dims.z);
                Quaternion r = Quaternion.Euler(0f, R(rng, 0f, 360f), 0f);
                BoxR(o, c, size, r, mat, false);
                if (kind == 1 && Chance(rng, 0.5f))
                    BoxR(o, c + r * new Vector3(0f, 0f, size.z * 0.5f + 0.03f), new Vector3(0.6f, size.y * 0.7f, 0.05f), r, StructureMat.LitWindow, false);
            }
        }

        static void DebrisChunk(PiecePlacement p, GrayboxSettings s, List<BoxSpec> o, System.Random rng)
        {
            float scale = Mathf.Max(1f, p.dims.x);
            Vector3 size = new Vector3(R(rng, 0.4f, 1f), R(rng, 0.2f, 0.7f), R(rng, 0.4f, 1f)) * scale;
            Quaternion r = Quaternion.Euler(R(rng, 0f, 360f), R(rng, 0f, 360f), R(rng, 0f, 360f));
            BoxR(o, Vector3.zero, size, r, Chance(rng, 0.25f) ? StructureMat.Metal : StructureMat.Concrete, true);

            if (Chance(rng, 0.5f))
            {
                int bars = rng.Next(1, 4);
                for (int b = 0; b < bars; b++)
                {
                    Vector3 dir = r * new Vector3(R(rng, -1f, 1f), R(rng, -1f, 1f), 1f);
                    Bar(o, r * new Vector3(0f, 0f, size.z * 0.4f), dir, s.rebarLength * R(rng, 0.5f, 1.2f), 0.14f, StructureMat.Metal);
                }
            }
        }
    }
}
