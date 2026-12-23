using System.Text.Json.Nodes;
using Trellis2;
using Trellis2.Parameters;

public class WorkflowTests
{
    private static JsonObject Build(Action<ParameterSet>? change = null, string? mask = null)
    {
        var p = new ParameterSet();
        change?.Invoke(p);
        return WorkflowBuilder.Build(p, "bild.png", mask, "studio/test");
    }
    private static JsonNode? In(JsonObject g, string node, string input) => g[node]!["inputs"]![input];

    [Fact]
    public void Every_workflow_input_is_adjustable()
    {
        // Set per run or per LOD row instead of through the catalogue.
        var elsewhere = new HashSet<string> { "122.image", "900.filename_prefix", "87.batch_size", "94.target_resolution",
            "186.target_face_count", "147.texture_size", "224.resolution", "233.resolution" };
        var bound = ParameterCatalog.All.SelectMany(p => p.Bindings).ToHashSet();
        var missing = new List<string>();
        foreach (var node in WorkflowBuilder.LoadTemplate())
            foreach (var input in node.Value!["inputs"]!.AsObject())
                if (input.Value is not JsonArray && !bound.Contains($"{node.Key}.{input.Key}") && !elsewhere.Contains($"{node.Key}.{input.Key}"))
                    missing.Add($"{node.Key}.{input.Key}");
        Assert.Empty(missing);
    }

    [Fact]
    public void Every_binding_points_to_an_existing_node()
    {
        var t = WorkflowBuilder.LoadTemplate();
        Assert.All(ParameterCatalog.All.SelectMany(p => p.Bindings), b => Assert.True(t.ContainsKey(b.Split('.')[0]), b));
    }

    [Theory]
    [InlineData("512")]
    [InlineData("1024")]
    public void All_links_lead_to_existing_nodes(string res)
    {
        var g = Build(p => p["shape.resolution"] = res);
        foreach (var n in g)
            foreach (var i in n.Value!["inputs"]!.AsObject())
                if (i.Value is JsonArray a) Assert.True(g.ContainsKey(a[0]!.GetValue<string>()), $"{n.Key}.{i.Key} -> {a[0]}");
    }

    [Fact]
    public void Each_lod_gets_its_own_branch_and_numbers()
    {
        var g = Build();
        Assert.Equal(20000, In(g, "lod0_186", "target_face_count")!.GetValue<int>());
        Assert.Equal(200, In(g, "lod3_186", "target_face_count")!.GetValue<int>());
        Assert.Equal("lod3_186", In(g, "lod3_238", "mesh")![0]!.GetValue<string>());
        Assert.Equal("241", In(g, "lod3_186", "mesh")![0]!.GetValue<string>());
        Assert.False(g.ContainsKey("lod3_224"));               // no normal map in LOD3
        Assert.Null(In(g, "lod3_210", "normal_map"));
        Assert.False(g.ContainsKey("186"));
    }

    [Fact]
    public void Changing_only_lods_leaves_the_neural_part_untouched()
    {
        var a = Build(); var b = Build(p => p.Lods[1].Triangles = 777);
        foreach (var id in a.Select(n => n.Key).Where(k => !k.StartsWith("lod"))) Assert.Equal(a[id]!.ToJsonString(), b[id]!.ToJsonString());
    }

    [Fact]
    public void One_seed_drives_all_stages_unless_separated()
    {
        var g = Build(p => p["seed.main"] = 7);
        Assert.All(new[] { "3", "18", "23", "12" }, n => Assert.Equal(7, In(g, n, "seed")!.GetValue<long>()));
        g = Build(p => { p["seed.separate"] = true; p["seed.texture"] = 99; });
        Assert.Equal(99, In(g, "12", "seed")!.GetValue<long>());
        Assert.Equal(56, In(g, "3", "seed")!.GetValue<long>());
    }

    [Fact]
    public void Mode_dependent_inputs_follow_the_mode()
    {
        var g = Build(p => { p["remesh.mode"] = "sdf"; p["decimate.mode"] = "qem"; });
        Assert.Null(In(g, "241", "sign_mode.fill"));
        Assert.NotNull(In(g, "241", "sign_mode.manifold"));
        Assert.NotNull(In(g, "lod0_186", "placement_mode.clamp_v_to_edge"));
        Assert.Null(In(Build(), "lod0_186", "placement_mode.clamp_v_to_edge"));
    }

    [Fact]
    public void Alpha_mask_is_inverted_and_own_mask_is_required()
    {
        var g = Build(p => p["seg.method"] = ParameterCatalog.SegAlpha);
        Assert.Equal("InvertMask", g["mask_invert"]!["class_type"]!.GetValue<string>());
        Assert.False(g.ContainsKey("192"));
        Assert.Throws<TrellisException>(() => Build(p => p["seg.method"] = ParameterCatalog.SegSam));
    }

    [Fact]
    public void Settings_survive_saving_and_are_kept_in_range()
    {
        var p = new ParameterSet(); p["crop.pad"] = 99; p["remesh.qef"] = true; p["shape.resolution"] = "1536"; p.Lods.RemoveAt(3);
        var q = p.Clone();
        Assert.Equal(2.0, q.Number("crop.pad"));
        Assert.True(q.Flag("remesh.qef"));
        Assert.Equal("1536", q.Text("shape.resolution"));
        Assert.Equal(3, q.Lods.Count);
    }

    [Fact]
    public void Presets_keep_the_lod_table()
    {
        var p = new ParameterSet(); p.Lods.RemoveRange(1, 3);
        foreach (var n in Presets.Names) Presets.Apply(n, p);
        Assert.Single(p.Lods);
    }
}
