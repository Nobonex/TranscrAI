using System.ComponentModel;
using TranscrAI.ViewModels;

namespace TranscrAI.Views;

public partial class WindowsSetupView : ContentView
{
    public WindowsSetupView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (BindingContext is SetupWizardViewModel wizard)
                wizard.PropertyChanged += StepChanged;
        };
        Unloaded += (_, _) =>
        {
            if (BindingContext is SetupWizardViewModel wizard)
                wizard.PropertyChanged -= StepChanged;
        };
    }

    private async void StepChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SetupWizardViewModel.Step) && StepContent.ScrollY > 0)
            await StepContent.ScrollToAsync(0, 0, false);
    }
}
