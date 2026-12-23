using System.Windows.Controls;
using TrellisStudio.ViewModels;

namespace TrellisStudio.Views;

public partial class SettingsView : UserControl { public SettingsView() { InitializeComponent(); DataContext = new SettingsVm(); } }
