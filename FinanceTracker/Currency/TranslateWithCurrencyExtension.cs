using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;
using FinanceTracker.Localization;

namespace FinanceTracker.Currency;

[MarkupExtensionReturnType(typeof(object))]
public sealed class TranslateWithCurrencyExtension : MarkupExtension
{
    private sealed class FormattedCurrencyTextConverter : IMultiValueConverter
    {
        public static FormattedCurrencyTextConverter Instance { get; } = new();

        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (parameter is not string key || string.IsNullOrEmpty(key))
            {
                return string.Empty;
            }

            return LocalizationService.Current.Format(key, CurrencyService.Current.Code);
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    public TranslateWithCurrencyExtension()
    {
    }

    public TranslateWithCurrencyExtension(string key)
    {
        Key = key;
    }

    [ConstructorArgument("key")]
    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var multiBinding = new MultiBinding
        {
            Converter = FormattedCurrencyTextConverter.Instance,
            ConverterParameter = Key,
            Mode = BindingMode.OneWay
        };

        multiBinding.Bindings.Add(new Binding(nameof(LocalizationService.CurrentLanguage))
        {
            Source = LocalizationService.Current,
            Mode = BindingMode.OneWay
        });
        multiBinding.Bindings.Add(new Binding(nameof(CurrencyService.CurrentCurrency))
        {
            Source = CurrencyService.Current,
            Mode = BindingMode.OneWay
        });

        return multiBinding.ProvideValue(serviceProvider);
    }
}

