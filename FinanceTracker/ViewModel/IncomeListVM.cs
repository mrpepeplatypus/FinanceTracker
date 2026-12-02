using FinanceTracker.Model;
using LiveCharts;
using LiveCharts.Configurations;
using LiveCharts.Wpf;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace FinanceTracker.ViewModel
{
    public class IncomeListVM
    {
        public ObservableCollection<IncomeListModel> Incomes { get; set; }
        public SeriesCollection PieChartIncome { get; set; }
        public ICommand AddCommand { get; }
        public ICommand AddValueCommand { get; }
        public ICommand UndoCommand { get; }
        public ICommand RemoveCommand { get; }

        private static Brush Hex(string hex)
        {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
            brush.Freeze();
            return brush;
        }

        private readonly List<Brush> _colorPalette = new()
        {
            Hex("#2ECC71"),
            Hex("#3498DB"),
            Hex("#E74C3C"),
            Hex("#F1C40F"),
            Hex("#9B59B6"),
            Hex("#E67E22"),
            Hex("#1ABC9C"),
            Hex("#E84393"),
            Hex("#34495E"),
            Hex("#00CEC9")
        };

        private Brush GetNextColor()
        {
            var usedColors = Incomes.Select(i => i.Color).Where(c => c != null).ToHashSet();
            var available = _colorPalette.FirstOrDefault(b => !usedColors.Contains(b));
            if (available != null)
                return available;

            return _colorPalette[Incomes.Count % _colorPalette.Count];
        }

        public IncomeListVM()
        {
            Incomes = new ObservableCollection<IncomeListModel>
            {
                new IncomeListModel { Name = "Job" },
                new IncomeListModel { Name = "Freelancing" }
            };

            PieChartIncome = new SeriesCollection();

            foreach (var element in Incomes)
            {
                AddIncomeToChart(element);
            }

            AddCommand = new RelayCommand(ExecuteAdd);
            AddValueCommand = new RelayCommand<IncomeListModel>(ExecuteAddValue, CanExecuteAddValue);
            UndoCommand = new RelayCommand<IncomeListModel>(ExecuteUndo, CanExecuteUndo);
            RemoveCommand = new RelayCommand<IncomeListModel>(ExecuteRemove);
        }

        private void ExecuteAdd()
        {
            var newIncome = new IncomeListModel
            {
                Name = "New Income",
                Color = GetNextColor()
            };

            Incomes.Add(newIncome);
            AddIncomeToChart(newIncome);
        }

        private static bool CanExecuteAddValue(IncomeListModel item)
        {
            return item != null && TryParsePositiveDecimal(item.AmountToAdd, out _);
        }

        private static void ExecuteAddValue(IncomeListModel item)
        {
            if (item != null && TryParsePositiveDecimal(item.AmountToAdd, out decimal amount))
            {
                item.AddValue(amount);
                CommandManager.InvalidateRequerySuggested();
            }
        }

        private static bool CanExecuteUndo(IncomeListModel item)
        {
            return item != null && item.CanUndo;
        }

        private static void ExecuteUndo(IncomeListModel item)
        {
            if (item != null && item.Undo())
            {
                CommandManager.InvalidateRequerySuggested();
            }
        }

        private static bool TryParsePositiveDecimal(string? input, out decimal result)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                result = 0m;
                return false;
            }

            string normalized = input.Trim().Replace(',', '.');
            return decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out result) && result > 0;
        }

        private void AddIncomeToChart(IncomeListModel item)
        {
            if (item.Color == null)
            {
                item.Color = GetNextColor();
            }

            var series = new PieSeries
            {
                Values = new ChartValues<IncomeListModel> { item },
                Configuration = Mappers.Pie<IncomeListModel>().Value(model => (double)model.Value),
                DataLabels = true,
                Tag = item,
                Fill = item.Color
            };

            BindingOperations.SetBinding(series, PieSeries.TitleProperty, new Binding("Name") { Source = item });
            BindingOperations.SetBinding(series, PieSeries.FillProperty, new Binding("Color") { Source = item });

            PieChartIncome.Add(series);
        }

        private void RemoveIncomeFromChart(IncomeListModel item)
        {
            var seriesToRemove = PieChartIncome
                .OfType<PieSeries>()
                .FirstOrDefault(s => ReferenceEquals(s.Tag, item) || (s.Values != null && s.Values.Cast<object>().Contains(item)));

            if (seriesToRemove != null)
            {
                BindingOperations.ClearAllBindings(seriesToRemove);
                PieChartIncome.Remove(seriesToRemove);
            }
        }

        private void ExecuteRemove(IncomeListModel itemToRemove)
        {
            if (itemToRemove != null && Incomes.Contains(itemToRemove))
            {
                Incomes.Remove(itemToRemove);
                RemoveIncomeFromChart(itemToRemove);
            }
        }
    }
}
