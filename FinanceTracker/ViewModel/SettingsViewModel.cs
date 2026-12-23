using CommunityToolkit.Mvvm.ComponentModel;
using FinanceTracker.Localization;

namespace FinanceTracker.ViewModel;

public partial class SettingsViewModel : ObservableObject
{
    private readonly ILocalizationService _localization;

    public IReadOnlyList<LanguageOption> AvailableLanguages => _localization.SupportedLanguages;

    [ObservableProperty]
    private LanguageOption _selectedLanguage;

    public SettingsViewModel(ILocalizationService? localization = null)
    {
        _localization = localization ?? LocalizationService.Current;
        _selectedLanguage = ResolveOption(_localization.CurrentLanguage);
        _localization.LanguageChanged += OnLanguageChanged;
    }

    partial void OnSelectedLanguageChanged(LanguageOption value)
    {
        if (value is null)
        {
            return;
        }

        _localization.SetLanguage(value.Language);
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        var matching = ResolveOption(_localization.CurrentLanguage);
        if (!Equals(SelectedLanguage, matching))
        {
            SelectedLanguage = matching;
        }
    }

    private LanguageOption ResolveOption(AppLanguage language) =>
        AvailableLanguages.FirstOrDefault(o => o.Language == language) ?? AvailableLanguages[0];
}
