using System.Reflection;
using System.Windows.Data;
using System.Windows.Markup;
using FinanceTracker.Converters;
using FinanceTracker.Localization;

namespace FinanceTracker.Currency;

[MarkupExtensionReturnType(typeof(object))]
public sealed class CurrencyAmountExtension : MarkupExtension
{
    public CurrencyAmountExtension()
    {
    }

    public CurrencyAmountExtension(string path)
    {
        Path = path;
    }

    [ConstructorArgument("path")]
    public string Path { get; set; } = string.Empty;

    public CurrencyAmountFormat Format { get; set; } = CurrencyAmountFormat.Standard;

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var multiBinding = new MultiBinding
        {
            Converter = CurrencyAmountConverter.Instance,
            ConverterParameter = Format,
            Mode = BindingMode.OneWay
        };

        multiBinding.Bindings.Add(new Binding(Path) { Mode = BindingMode.OneWay });
        multiBinding.Bindings.Add(new Binding(nameof(CurrencyService.CurrentCurrency))
        {
            Source = CurrencyService.Current,
            Mode = BindingMode.OneWay
        });
        multiBinding.Bindings.Add(new Binding(nameof(LocalizationService.CurrentLanguage))
        {
            Source = LocalizationService.Current,
            Mode = BindingMode.OneWay
        });

        // DataGridBoundColumn.Binding is a CLR BindingBase property, not a DependencyProperty.
        if (serviceProvider.GetService(typeof(IProvideValueTarget)) is IProvideValueTarget target &&
            target.TargetProperty is PropertyInfo propertyInfo &&
            typeof(BindingBase).IsAssignableFrom(propertyInfo.PropertyType))
        {
            return multiBinding;
        }

        return multiBinding.ProvideValue(serviceProvider);
    }
}

