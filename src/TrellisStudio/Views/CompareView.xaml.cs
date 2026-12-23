using System.Windows;
using System.Windows.Controls;
using TrellisStudio.ViewModels;

namespace TrellisStudio.Views;

public partial class CompareView : UserControl
{
    public CompareVm Vm { get; } = new();
    public CompareView()
    {
        InitializeComponent();
        DataContext = Vm;
        Vm.Show = (a, b) => Viewer.ShowAsync(a, b);
        Vm.Measure = Viewer.MeasureAsync;
        Viewer.Failed += m => Vm.App.Error(new Trellis2.TrellisException(m));
    }
    private async void OnMode(object s, RoutedEventArgs e) { if (IsLoaded) await Viewer.SetModeAsync((string)((ComboBoxItem)Mode.SelectedItem).Tag, Wire.IsChecked == true); }
    private async void OnSpin(object s, RoutedEventArgs e) => await Viewer.RotateAsync(Spin.IsChecked == true);
}
