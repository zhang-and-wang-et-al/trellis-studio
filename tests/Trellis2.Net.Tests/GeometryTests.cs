using System.Numerics;
using Trellis2.Export;
using Trellis2.Geometry;
using Trellis2.Study;

public class GeometryTests
{
    /// <summary>Asymmetric closed L-shape, so orientation matters.</summary>
    private static MeshData Shape()
    {
        var v = new List<Vector3>(); var f = new List<int>();
        var outline = new[] { new Vector2(0, 0), new Vector2(4, 0), new Vector2(4, 1), new Vector2(1, 1), new Vector2(1, 2), new Vector2(0, 2) };
        foreach (var z in new[] { 0f, 0.7f }) foreach (var p in outline) v.Add(new Vector3(p.X, p.Y, z));
        foreach (var t in new[] { (0, 1, 2), (0, 2, 3), (0, 3, 5), (3, 4, 5) }) { f.AddRange(new[] { t.Item1, t.Item3, t.Item2 }); f.AddRange(new[] { 6 + t.Item1, 6 + t.Item2, 6 + t.Item3 }); }
        for (int i = 0; i < 6; i++) { int j = (i + 1) % 6; f.AddRange(new[] { i, j, 6 + j, i, 6 + j, 6 + i }); }
        return new MeshData { Positions = v.ToArray(), Indices = f.ToArray() };
    }

    [Fact]
    public void Stats_of_a_closed_shape()
    {
        var s = MeshStats.Measure(Shape());
        Assert.Equal(20, s.Triangles);
        Assert.Equal(1, s.Components);
        Assert.True(s.Watertight);
        Assert.Equal(2 * 5 + 12 * 0.7, s.SurfaceArea, 3);
    }

    [Fact]
    public void Open_edges_are_found()
    {
        var m = Shape(); m.Indices = m.Indices.Skip(3).ToArray();
        Assert.Equal(3, MeshStats.Measure(m).OpenEdges);
    }

    [Fact]
    public void Identical_is_zero_and_known_shift_is_measured()
    {
        var m = Shape();
        Assert.True(MeshDistance.Compare(m, m).MaxPercent < 0.001);
        var d = MeshDistance.Compare(m, m, Matrix4x4.CreateTranslation(0, 0, 0.1f));
        double diag = Math.Sqrt(16 + 4 + 0.49);
        Assert.InRange(d.MaxPercent, 99 * 0.1 / diag, 101 * 0.1 / diag);
    }

    [Theory]
    [InlineData(0.1f, 0.2f, 0.05f, 3f)]
    [InlineData(1.6f, 0.1f, -0.1f, 0.2f)]
    [InlineData(-0.1f, 3.0f, 1.5f, 40f)]
    public void Alignment_recovers_rotation_scale_and_position(float yaw, float pitch, float roll, float scale)
    {
        var m = Shape();
        var moved = MeshDistance.Transformed(m, Matrix4x4.CreateFromYawPitchRoll(yaw, pitch, roll) * Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(5, -3, 11));
        var t = MeshAlignment.Align(m, moved);
        Assert.True(MeshDistance.Compare(m, moved, t).MeanPercent < 0.2);
    }

    [Fact]
    public async Task Obj_export_has_size_ground_pivot_and_z_up()
    {
        string dir = Directory.CreateTempSubdirectory().FullName, glb = Path.Combine(dir, "a.obj");
        var m = Shape();
        File.WriteAllLines(glb, m.Positions.Select(p => FormattableString.Invariant($"v {p.X} {p.Y} {p.Z}")).Concat(m.Indices.Chunk(3).Select(t => $"f {t[0] + 1} {t[1] + 1} {t[2] + 1}")));
        var files = await ModelExporter.ExportAsync(new[] { ("LOD0", glb) }, "test", Path.Combine(dir, "x"), new ExportSettings { SizeMeters = 10 }, new Trellis2.Backend.TrellisOptions());
        var (lo, hi) = MeshData.Load(files[0]).Bounds();
        Assert.Equal(0, lo.Z, 3); Assert.Equal(10, hi.Z, 3);
        Assert.Equal(0, lo.X + hi.X, 3);
        Assert.Equal(20, MeshStats.Measure(files[0]).Triangles);
        Assert.True(MeshStats.Measure(files[0]).Watertight);
        Directory.Delete(dir, true);
    }

    [Fact]
    public void Csv_is_readable_by_german_excel() => Assert.Equal("a;1,5;ja;\"x;y\"", Csv.Line(new object?[] { "a", 1.5, true, "x;y" }));
}
