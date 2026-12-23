using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Trellis2.Parameters;
using Trellis2.Segmentation;
using TrellisStudio.ViewModels;

namespace TrellisStudio.Views;

public partial class GenerateView : UserControl
{
    public GenerateVm Vm { get; } = new();
    private string? _shownRun;
    private ImageItem? _watched;

    public GenerateView()
    {
        InitializeComponent();
        DataContext = Vm;
        Viewer.Failed += m => Vm.App.Error(new Trellis2.TrellisException(m));
        Vm.PropertyChanged += OnVm;
        // Committing the cell being edited, otherwise a typed number would be ignored by a click on a button.
        LodGrid.LostKeyboardFocus += (_, e) => { if (e.NewFocus is DependencyObject d && !IsInside(d, LodGrid)) LodGrid.CommitEdit(DataGridEditingUnit.Row, true); };
        Loaded += (_, _) => { if (_shownRun == null) ShowModel(); };
    }

    private void OnVm(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GenerateVm.Lod)) ShowModel();
        if (e.PropertyName == nameof(GenerateVm.Image))
        {
            if (_watched != null) _watched.Clicks.CollectionChanged -= OnClicks;
            _watched = Vm.Image;
            if (_watched != null) _watched.Clicks.CollectionChanged += OnClicks;
            DrawMarks();
        }
    }

    private async void ShowModel()
    {
        try
        {
            var (run, lod) = (Vm.Run, Vm.Lod);
            if (run == null || lod == null) { if (run == null) await Viewer.ShowAsync(null, message: "Hier erscheint dein 3D-Modell.\n\n1. Bild laden\n2. 3D-Modell erzeugen"); return; }
            bool same = _shownRun == run.Id; _shownRun = run.Id;
            var t = lod.Stats;
            LodInfo.Text = $"{run.ObjectName} · {lod.Name}: {t.Triangles:N0} Dreiecke, {t.VerticesWelded:N0} Punkte, Textur {t.TextureSize} px, {t.FileBytes / 1e6:0.0} MB, {(t.Watertight ? "geschlossenes Netz" : $"{t.OpenEdges} offene und {t.NonManifoldEdges} unsaubere Kanten")}"
                + (lod.ToFirstLod is { } d ? $", Abweichung zur ersten Stufe im Mittel {d.MeanPercent:0.00} % und höchstens {d.MaxPercent:0.0} %" : "")
                + $"\nLauf: {run.SecondsTotal:0} s, Seed {run.Seed}, Detailstufe {run.Resolution}, Grafikspeicher bis {run.VramPeakMiB / 1024.0:0.0} GB";
            await Viewer.ShowAsync(new ViewerModel(run.PathOf(lod), ""), keepCamera: same);
        }
        catch (Exception e) { Vm.App.Error(e); }
    }

    private async void OnMode(object s, RoutedEventArgs e) { if (IsLoaded) await Viewer.SetModeAsync((string)((ComboBoxItem)Mode.SelectedItem).Tag, Wire.IsChecked == true); }
    private async void OnSpin(object s, RoutedEventArgs e) => await Viewer.RotateAsync(Spin.IsChecked == true);
    private async void OnResetCamera(object s, RoutedEventArgs e) => await Viewer.ResetCameraAsync();

    private void OnDragOver(object s, DragEventArgs e) { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; }
    private void OnDrop(object s, DragEventArgs e) { if (e.Data.GetData(DataFormats.FileDrop) is string[] f) Vm.Add(f); }

    private void OnPictureClick(object s, MouseButtonEventArgs e)
    {
        if (!Vm.NeedsClicks || Vm.Image == null) return;
        var p = e.GetPosition(Picture); BitmapSource b = Vm.Image.Picture;
        Vm.Image.Clicks.Add(new ClickPoint { X = Math.Round(p.X / Picture.ActualWidth * b.PixelWidth), Y = Math.Round(p.Y / Picture.ActualHeight * b.PixelHeight), IsObject = e.ChangedButton == MouseButton.Left });
    }
    private void OnPictureSize(object s, SizeChangedEventArgs e) => DrawMarks();
    private void OnClicks(object? s, NotifyCollectionChangedEventArgs e) => DrawMarks();
    private void DrawMarks()
    {
        Marks.Children.Clear();
        if (Vm.Image == null) return;
        foreach (var c in Vm.Image.Clicks)
        {
            var dot = new Ellipse { Width = 12, Height = 12, Stroke = Brushes.White, StrokeThickness = 2, Fill = c.IsObject ? Brushes.LimeGreen : Brushes.Crimson };
            Canvas.SetLeft(dot, c.X / Vm.Image.Picture.PixelWidth * Picture.ActualWidth - 6); Canvas.SetTop(dot, c.Y / Vm.Image.Picture.PixelHeight * Picture.ActualHeight - 6);
            Marks.Children.Add(dot);
        }
    }

    private void CommitOnEnter(object s, KeyEventArgs e) { if (e.Key == Key.Enter) ((TextBox)s).GetBindingExpression(TextBox.TextProperty)?.UpdateSource(); }
    // Scrolling the page must not silently change a drop-down.
    private void NoWheel(object s, MouseWheelEventArgs e)
    {
        if (((ComboBox)s).IsDropDownOpen) return;
        e.Handled = true;
        ((UIElement)((FrameworkElement)s).Parent).RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
    }
    private static bool IsInside(DependencyObject? d, DependencyObject parent) { for (; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d)) if (d == parent) return true; return false; }
}
