using System.Windows.Controls;
using System.Windows.Input;
using TrellisStudio.ViewModels;

namespace TrellisStudio.Views;

public partial class RunsView : UserControl
{
    public RunsVm Vm { get; } = new();
    public RunsView() { InitializeComponent(); DataContext = Vm; }
    private void OnDouble(object s, MouseButtonEventArgs e) => Vm.ShowCommand.Execute(null);
}
