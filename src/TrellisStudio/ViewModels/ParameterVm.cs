using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Trellis2.Parameters;

namespace TrellisStudio.ViewModels;

public sealed record ChoiceItem(string Value, string Label) { public override string ToString() => Label; }

/// <summary>One setting on screen.</summary>
public sealed partial class ParameterVm : ObservableObject
{
    private readonly ParametersVm _owner;
    public ParameterDefinition Def { get; }
    public ObservableCollection<ChoiceItem> Choices { get; } = new();
    [ObservableProperty] private bool _isShown = true;

    public ParameterVm(ParameterDefinition def, ParametersVm owner) { Def = def; _owner = owner; SetChoices(def.Choices); }

    public string Kind => Def.Kind switch { ParameterKind.Switch => "Switch", ParameterKind.Choice => "Choice", ParameterKind.Color => "Color", _ => "Number" };
    // A slider over billions of values would be useless.
    public bool HasSlider => Kind == "Number" && (Def.Max - Def.Min) / Def.Step <= 10000;
    public bool IsSeed => Def.Key.StartsWith("seed.") && Kind == "Number";
    private object Value { get => _owner.Set[Def.Key]; set { if (Equals(Value, ParameterSet.Coerce(Def, value))) { Refresh(); return; } _owner.Set[Def.Key] = value; Refresh(); _owner.OnChanged(); } }

    public double Number { get => Convert.ToDouble(Value, CultureInfo.InvariantCulture); set => Value = Def.Kind == ParameterKind.Integer ? value : Math.Round(value, 5); }
    public string Text
    {
        get => Value is double d ? d.ToString("0.#####", CultureInfo.CurrentCulture) : Convert.ToString(Value, CultureInfo.CurrentCulture) ?? "";
        set
        {
            if (Kind == "Color") { if (System.Text.RegularExpressions.Regex.IsMatch(value, "^#[0-9a-fA-F]{6}$")) Value = value; else Refresh(); }
            else if (double.TryParse(value.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) Value = d;
            else Refresh();
        }
    }
    public bool Flag { get => Value is true; set => Value = value; }
    public ChoiceItem? Choice { get => Choices.FirstOrDefault(c => c.Value == Value.ToString()); set { if (value != null) Value = value.Value; } }

    public bool IsChanged => !Equals(Value, ParameterSet.Coerce(Def, Def.Default));
    public string Tip => $"{Def.Help}\n\nStandard: {DefaultText}" + (Kind == "Number" ? $"\nBereich: {Def.Min:0.####} bis {Def.Max:0.####}" : "") + $"\nInterner Name: {Def.Key}";
    private string DefaultText => Def.Default is bool b ? (b ? "an" : "aus") : Def.ChoiceLabels.TryGetValue(Def.Default.ToString()!, out var l) ? l : Convert.ToString(Def.Default, CultureInfo.CurrentCulture)!;

    public void SetChoices(IEnumerable<string> values)
    {
        Choices.Clear();
        foreach (var v in values) Choices.Add(new ChoiceItem(v, Def.ChoiceLabels.TryGetValue(v, out var l) ? l : v));
        OnPropertyChanged(nameof(Choice));
    }

    [RelayCommand] private void Reset() => Value = Def.Default;
    [RelayCommand] private void Dice() => Value = (double)Random.Shared.NextInt64(0, 4294967295);

    public void Refresh() { foreach (var n in new[] { nameof(Number), nameof(Text), nameof(Flag), nameof(Choice), nameof(IsChanged) }) OnPropertyChanged(n); }
}

public sealed partial class ParameterGroupVm : ObservableObject
{
    public string Name { get; init; } = "";
    public List<ParameterVm> Items { get; init; } = new();
    [ObservableProperty] private bool _isShown = true;
    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private string _changedText = "";
}

/// <summary>All settings with the three detail levels and the search box.</summary>
public sealed partial class ParametersVm : ObservableObject
{
    public ParameterSet Set { get; private set; } = new();
    public List<ParameterGroupVm> Groups { get; }
    public ObservableCollection<LodSpec> Lods { get; } = new();
    [ObservableProperty] private DetailLevel _level = DetailLevel.Einfach;
    [ObservableProperty] private string _search = "";
    public event Action? Changed;

    public ParametersVm()
    {
        Groups = ParameterCatalog.All.GroupBy(p => p.Group).Select((g, i) => new ParameterGroupVm { Name = g.Key, IsOpen = i < 2, Items = g.Select(p => new ParameterVm(p, this)).ToList() }).ToList();
        LoadLods();
        OnChanged();
    }

    public IEnumerable<ParameterVm> All => Groups.SelectMany(g => g.Items);
    public ParameterVm this[string key] => All.First(p => p.Def.Key == key);

    public void Replace(ParameterSet set) { Set = set; LoadLods(); foreach (var p in All) p.Refresh(); OnChanged(); }
    private void LoadLods() { Lods.Clear(); foreach (var l in Set.Lods) Lods.Add(l); }

    /// <summary>A copy that a background run can use while the user keeps editing.</summary>
    public ParameterSet Snapshot() { Set.Lods = Lods.Select(l => l.Clone()).ToList(); return Set.Clone(); }

    partial void OnLevelChanged(DetailLevel value) => OnChanged();
    partial void OnSearchChanged(string value) => OnChanged();

    public void OnChanged()
    {
        string s = Search.Trim();
        foreach (var g in Groups)
        {
            foreach (var p in g.Items)
                p.IsShown = s == "" ? p.Def.Level <= Level && Set.IsVisible(p.Def)
                    : (p.Def.Label + " " + p.Def.Help + " " + p.Def.Key + " " + g.Name).Contains(s, StringComparison.CurrentCultureIgnoreCase);
            g.IsShown = g.Items.Any(p => p.IsShown);
            if (s != "" && g.IsShown) g.IsOpen = true;
            int n = g.Items.Count(p => p.IsChanged);
            g.ChangedText = n == 0 ? "" : n == 1 ? "1 geändert" : $"{n} geändert";
        }
        Changed?.Invoke();
    }
}
