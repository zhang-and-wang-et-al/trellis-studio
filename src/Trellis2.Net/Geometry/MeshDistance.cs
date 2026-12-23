using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

namespace Trellis2.Geometry
{
    /// <summary>Bounding-volume tree for "closest point on the surface" queries.</summary>
    internal sealed class SurfaceTree
    {
        private struct Box { public Vector3 Lo, Hi; public int Left, Right, Start, Count; }
        private readonly Vector3[] _a, _b, _c;
        private readonly int[] _order;
        private readonly List<Box> _nodes = new List<Box>();

        public SurfaceTree(MeshData m)
        {
            int n = m.TriangleCount;
            _a = new Vector3[n]; _b = new Vector3[n]; _c = new Vector3[n];
            var center = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                _a[i] = m.Positions[m.Indices[3 * i]]; _b[i] = m.Positions[m.Indices[3 * i + 1]]; _c[i] = m.Positions[m.Indices[3 * i + 2]];
                center[i] = (_a[i] + _b[i] + _c[i]) / 3;
            }
            _order = Enumerable.Range(0, n).ToArray();
            Build(center, 0, n);
        }

        private int Build(Vector3[] center, int start, int count)
        {
            var box = new Box { Lo = new Vector3(float.MaxValue), Hi = new Vector3(float.MinValue), Start = start, Count = count, Left = -1 };
            for (int i = start; i < start + count; i++)
            {
                int t = _order[i];
                box.Lo = Vector3.Min(box.Lo, Vector3.Min(_a[t], Vector3.Min(_b[t], _c[t])));
                box.Hi = Vector3.Max(box.Hi, Vector3.Max(_a[t], Vector3.Max(_b[t], _c[t])));
            }
            int id = _nodes.Count;
            _nodes.Add(box);
            if (count > 6)
            {
                var s = box.Hi - box.Lo;
                int axis = s.X >= s.Y && s.X >= s.Z ? 0 : s.Y >= s.Z ? 1 : 2;
                var keys = new float[count];
                for (int i = 0; i < count; i++) { var c = center[_order[start + i]]; keys[i] = axis == 0 ? c.X : axis == 1 ? c.Y : c.Z; }
                var part = new int[count];
                Array.Copy(_order, start, part, 0, count);
                Array.Sort(keys, part);
                Array.Copy(part, 0, _order, start, count);
                int half = count / 2;
                box.Left = Build(center, start, half);
                box.Right = Build(center, start + half, count - half);
                _nodes[id] = box;
            }
            return id;
        }

        public Vector3 Closest(Vector3 p, out float distance)
        {
            float best = float.MaxValue; Vector3 result = p;
            var stack = new int[64]; int top = 0; stack[top++] = 0;
            while (top > 0)
            {
                var n = _nodes[stack[--top]];
                if (BoxDistance(n, p) >= best) continue;
                if (n.Left < 0)
                {
                    for (int i = n.Start; i < n.Start + n.Count; i++)
                    {
                        int t = _order[i];
                        var q = ClosestOnTriangle(p, _a[t], _b[t], _c[t]);
                        float d = Vector3.DistanceSquared(p, q);
                        if (d < best) { best = d; result = q; }
                    }
                }
                else
                {
                    bool leftFirst = BoxDistance(_nodes[n.Left], p) < BoxDistance(_nodes[n.Right], p);
                    stack[top++] = leftFirst ? n.Right : n.Left;
                    stack[top++] = leftFirst ? n.Left : n.Right;
                }
            }
            distance = MathF.Sqrt(best);
            return result;
        }

        private static float BoxDistance(in Box b, Vector3 p) => Vector3.DistanceSquared(p, Vector3.Clamp(p, b.Lo, b.Hi));

        // Ericson, Real-Time Collision Detection, 5.1.5
        private static Vector3 ClosestOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0 && d2 <= 0) return a;
            var bp = p - b; float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0 && d4 <= d3) return b;
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0 && d1 >= 0 && d3 <= 0) return a + ab * (d1 / Math.Max(d1 - d3, 1e-30f));
            var cp = p - c; float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0 && d5 <= d6) return c;
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0 && d2 >= 0 && d6 <= 0) return a + ac * (d2 / Math.Max(d2 - d6, 1e-30f));
            float va = d3 * d6 - d5 * d4;
            if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) return b + (c - b) * ((d4 - d3) / Math.Max(d4 - d3 + (d5 - d6), 1e-30f));
            float sum = va + vb + vc;
            if (sum == 0) return a;
            return a + ab * (vb / sum) + ac * (vc / sum);
        }
    }

    /// <summary>How far two surfaces are apart. All values in percent of the reference's bounding-box diagonal.</summary>
    public sealed class DistanceResult
    {
        /// <summary>Mean of both directions (symmetric Chamfer distance, not squared).</summary>
        public double MeanPercent { get; set; }
        public double P95Percent { get; set; }
        /// <summary>Largest sampled deviation (approximate Hausdorff distance).</summary>
        public double MaxPercent { get; set; }
        /// <summary>Share of the surface that lies within 1 % of the diagonal (F-score at 1 %).</summary>
        public double FScore1Percent { get; set; }
    }

    public static class MeshDistance
    {
        public static DistanceResult Compare(MeshData reference, MeshData other, Matrix4x4? otherToReference = null, int samples = 30000)
        {
            var o = otherToReference.HasValue ? Transformed(other, otherToReference.Value) : other;
            var (lo, hi) = reference.Bounds();
            double diag = (hi - lo).Length();
            var ab = Distances(Sample(reference, samples, 1), new SurfaceTree(o));
            var ba = Distances(Sample(o, samples, 2), new SurfaceTree(reference));
            var all = ab.Concat(ba).OrderBy(x => x).ToArray();
            double recall = ab.Count(d => d <= diag * 0.01) / (double)ab.Length, precision = ba.Count(d => d <= diag * 0.01) / (double)ba.Length;
            return new DistanceResult
            {
                MeanPercent = 100 * (ab.Average() + ba.Average()) / 2 / diag,
                P95Percent = 100 * all[(int)(all.Length * 0.95)] / diag,
                MaxPercent = 100 * all[^1] / diag,
                FScore1Percent = precision + recall == 0 ? 0 : 100 * 2 * precision * recall / (precision + recall)
            };
        }

        public static MeshData Transformed(MeshData m, Matrix4x4 t) =>
            new MeshData { Positions = m.Positions.Select(p => Vector3.Transform(p, t)).ToArray(), Indices = m.Indices };

        internal static float[] Distances(Vector3[] pts, SurfaceTree tree)
        {
            var d = new float[pts.Length];
            Parallel.For(0, pts.Length, i => tree.Closest(pts[i], out d[i]));
            return d;
        }

        /// <summary>Points spread evenly over the surface; fixed seed, so repeated measurements agree.</summary>
        internal static Vector3[] Sample(MeshData m, int count, int seed)
        {
            var cum = new double[m.TriangleCount];
            double sum = 0;
            for (int i = 0; i < cum.Length; i++)
            {
                var a = m.Positions[m.Indices[3 * i]];
                sum += Vector3.Cross(m.Positions[m.Indices[3 * i + 1]] - a, m.Positions[m.Indices[3 * i + 2]] - a).Length();
                cum[i] = sum;
            }
            var rnd = new Random(seed);
            var pts = new Vector3[count];
            for (int k = 0; k < count; k++)
            {
                int t = Array.BinarySearch(cum, rnd.NextDouble() * sum);
                if (t < 0) t = Math.Min(~t, cum.Length - 1);
                float r = MathF.Sqrt((float)rnd.NextDouble()), s = (float)rnd.NextDouble();
                pts[k] = m.Positions[m.Indices[3 * t]] * (1 - r) + m.Positions[m.Indices[3 * t + 1]] * (r * (1 - s)) + m.Positions[m.Indices[3 * t + 2]] * (r * s);
            }
            return pts;
        }
    }

    /// <summary>
    /// Lays one model over another. Needed for hand-made models, whose size, position and axes differ.
    /// Tries the 24 right-angled orientations, then refines position, rotation and uniform scale (ICP).
    /// </summary>
    public static class MeshAlignment
    {
        public static Matrix4x4 Align(MeshData reference, MeshData moving, int samples = 2500)
        {
            var refTree = new SurfaceTree(reference);
            var movTree = new SurfaceTree(moving);
            var refPts = MeshDistance.Sample(reference, samples, 3);
            var movPts = MeshDistance.Sample(moving, samples, 4);
            var (rl, rh) = reference.Bounds(); var (ml, mh) = moving.Bounds();
            float scale = (rh - rl).Length() / Math.Max((mh - ml).Length(), 1e-12f);

            var starts = Rotations().Select(r =>
            {
                var t = Matrix4x4.CreateTranslation(-(ml + mh) / 2) * r * Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation((rl + rh) / 2);
                return (Transform: t, Error: Error(t, refPts, movPts, refTree, movTree));
            }).OrderBy(x => x.Error).Take(4);

            var best = (Transform: Matrix4x4.Identity, Error: double.MaxValue);
            foreach (var s in starts)
            {
                var t = s.Transform;
                for (int i = 0; i < 40; i++)
                {
                    var next = Step(t, refPts, movPts, refTree, movTree);
                    if (!Matrix4x4.Invert(next, out _)) break;
                    t = next;
                }
                double e = Error(t, refPts, movPts, refTree, movTree);
                if (e < best.Error) best = (t, e);
            }
            return best.Transform;
        }

        private static double Error(Matrix4x4 t, Vector3[] refPts, Vector3[] movPts, SurfaceTree refTree, SurfaceTree movTree)
        {
            Matrix4x4.Invert(t, out var inv);
            float scale = MathF.Cbrt(MathF.Abs(t.GetDeterminant()));
            return MeshDistance.Distances(movPts.Select(p => Vector3.Transform(p, t)).ToArray(), refTree).Average()
                 + MeshDistance.Distances(refPts.Select(p => Vector3.Transform(p, inv)).ToArray(), movTree).Average() * scale;
        }

        // Pairs from both directions: with only one direction the moving model can shrink into the reference.
        private static Matrix4x4 Step(Matrix4x4 t, Vector3[] refPts, Vector3[] movPts, SurfaceTree refTree, SurfaceTree movTree)
        {
            Matrix4x4.Invert(t, out var inv);
            int n = movPts.Length;
            var from = new Vector3[n + refPts.Length]; var to = new Vector3[from.Length];
            Parallel.For(0, n, i => { from[i] = movPts[i]; to[i] = refTree.Closest(Vector3.Transform(movPts[i], t), out _); });
            Parallel.For(0, refPts.Length, i => { from[n + i] = movTree.Closest(Vector3.Transform(refPts[i], inv), out _); to[n + i] = refPts[i]; });
            return Similarity(from, to);
        }

        /// <summary>Best rotation, uniform scale and translation for given point pairs (Horn 1987, unit quaternions).</summary>
        internal static Matrix4x4 Similarity(Vector3[] from, Vector3[] to)
        {
            var cf = Mean(from); var ct = Mean(to);
            var s = new double[3, 3]; double nf = 0, nt = 0;
            for (int i = 0; i < from.Length; i++)
            {
                var a = from[i] - cf; var b = to[i] - ct;
                nf += a.LengthSquared(); nt += b.LengthSquared();
                s[0, 0] += a.X * b.X; s[0, 1] += a.X * b.Y; s[0, 2] += a.X * b.Z;
                s[1, 0] += a.Y * b.X; s[1, 1] += a.Y * b.Y; s[1, 2] += a.Y * b.Z;
                s[2, 0] += a.Z * b.X; s[2, 1] += a.Z * b.Y; s[2, 2] += a.Z * b.Z;
            }
            var m = new double[4, 4];
            m[0, 0] = s[0, 0] + s[1, 1] + s[2, 2]; m[0, 1] = s[1, 2] - s[2, 1]; m[0, 2] = s[2, 0] - s[0, 2]; m[0, 3] = s[0, 1] - s[1, 0];
            m[1, 1] = s[0, 0] - s[1, 1] - s[2, 2]; m[1, 2] = s[0, 1] + s[1, 0]; m[1, 3] = s[2, 0] + s[0, 2];
            m[2, 2] = -s[0, 0] + s[1, 1] - s[2, 2]; m[2, 3] = s[1, 2] + s[2, 1]; m[3, 3] = -s[0, 0] - s[1, 1] + s[2, 2];
            for (int i = 0; i < 4; i++) for (int j = 0; j < i; j++) m[i, j] = m[j, i];
            var q = LargestEigenvector(m);
            var rot = Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(new Quaternion((float)q[1], (float)q[2], (float)q[3], (float)q[0])));
            float scale = (float)Math.Sqrt(nt / Math.Max(nf, 1e-30));
            return Matrix4x4.CreateTranslation(-cf) * rot * Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(ct);
        }

        private static Vector3 Mean(Vector3[] v) { double x = 0, y = 0, z = 0; foreach (var p in v) { x += p.X; y += p.Y; z += p.Z; } return new Vector3((float)(x / v.Length), (float)(y / v.Length), (float)(z / v.Length)); }

        // Jacobi rotations; exact enough for 4x4 after a few sweeps.
        private static double[] LargestEigenvector(double[,] a)
        {
            var v = new double[4, 4]; for (int i = 0; i < 4; i++) v[i, i] = 1;
            for (int sweep = 0; sweep < 30; sweep++)
                for (int p = 0; p < 3; p++)
                    for (int q = p + 1; q < 4; q++)
                    {
                        if (Math.Abs(a[p, q]) < 1e-300) continue;
                        double th = (a[q, q] - a[p, p]) / (2 * a[p, q]);
                        double t = (th >= 0 ? 1 : -1) / (Math.Abs(th) + Math.Sqrt(th * th + 1)), c = 1 / Math.Sqrt(t * t + 1), s = t * c;
                        for (int k = 0; k < 4; k++) { double x = a[k, p], y = a[k, q]; a[k, p] = c * x - s * y; a[k, q] = s * x + c * y; }
                        for (int k = 0; k < 4; k++) { double x = a[p, k], y = a[q, k]; a[p, k] = c * x - s * y; a[q, k] = s * x + c * y; }
                        for (int k = 0; k < 4; k++) { double x = v[k, p], y = v[k, q]; v[k, p] = c * x - s * y; v[k, q] = s * x + c * y; }
                    }
            int best = 0; for (int i = 1; i < 4; i++) if (a[i, i] > a[best, best]) best = i;
            return new[] { v[0, best], v[1, best], v[2, best], v[3, best] };
        }

        private static IEnumerable<Matrix4x4> Rotations()
        {
            var axes = new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ };
            foreach (var x in axes)
                foreach (var y in axes.Where(y => Vector3.Dot(x, y) == 0))
                {
                    var z = Vector3.Cross(x, y);
                    yield return new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
                }
        }
    }
}
