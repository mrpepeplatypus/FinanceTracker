using FinanceTracker.Localization;

namespace FinanceTracker.Services;

public interface IUserSettingsStore
{
    AppLanguage LoadLanguage();
    void SaveLanguage(AppLanguage language);
}

