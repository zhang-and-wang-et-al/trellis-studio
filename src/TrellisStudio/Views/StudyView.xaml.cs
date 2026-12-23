using System.Windows.Controls;
using TrellisStudio.ViewModels;

namespace TrellisStudio.Views;

public partial class StudyView : UserControl
{
    public StudyVm Vm { get; } = new();
    public StudyView()
    {
        InitializeComponent();
        DataContext = Vm;
        Vm.Show = (a, b) => Viewer.ShowAsync(a, b, message: "Hier erscheinen die Paare für die Bewertung.");
        Viewer.Failed += m => Vm.App.Error(new Trellis2.TrellisException(m));
        Loaded += async (_, _) => { if (!Vm.IsRating) await Vm.Show(null, null); };
    }
}
