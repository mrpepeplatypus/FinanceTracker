using FinanceTracker.Model;
using LiveCharts;
using LiveCharts.Configurations;
using LiveCharts.Wpf;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace FinanceTracker.ViewModel
{
    public class InvestmentsListVM
    {
        public ObservableCollection<InvestmentsListModel> Investments { get; set; }
        public SeriesCollection PieChartInvestments { get; set; }
        public ICommand AddCommand { get; }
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
            var usedColors = Investments.Select(i => i.Color).Where(c => c != null).ToHashSet();
            var available = _colorPalette.FirstOrDefault(b => !usedColors.Contains(b));
            if (available != null)
                return available;

            return _colorPalette[Investments.Count % _colorPalette.Count];
        }

        public InvestmentsListVM()
        {
            Investments = new ObservableCollection<InvestmentsListModel>
            {
                new InvestmentsListModel { Name = "Stocks", Value = 1000 },
                new InvestmentsListModel { Name = "ETFs", Value = 250 }
            };

            PieChartInvestments = new SeriesCollection();

            foreach (var element in Investments)
            {
                AddInvestmentToChart(element);
            }

            AddCommand = new RelayCommand(ExecuteAdd);
            RemoveCommand = new RelayCommand<InvestmentsListModel>(ExecuteRemove);
        }

        private void ExecuteAdd()
        {
            var newInvestment = new InvestmentsListModel
            {
                Name = "New Investment",
                Value = 1000,
                Color = GetNextColor()
            };

            Investments.Add(newInvestment);
            AddInvestmentToChart(newInvestment);
        }

        private void AddInvestmentToChart(InvestmentsListModel item)
        {
            if (item.Color == null)
            {
                item.Color = GetNextColor();
            }

            var series = new PieSeries
            {
                Values = new ChartValues<InvestmentsListModel> { item },
                Configuration = Mappers.Pie<InvestmentsListModel>().Value(model => (double)model.Value),
                DataLabels = true,
                Tag = item,
                Fill = item.Color
            };

            BindingOperations.SetBinding(series, PieSeries.TitleProperty, new Binding("Name") { Source = item });
            BindingOperations.SetBinding(series, PieSeries.FillProperty, new Binding("Color") { Source = item });

            PieChartInvestments.Add(series);
        }

        private void RemoveInvestmentFromChart(InvestmentsListModel item)
        {
            var seriesToRemove = PieChartInvestments
                .OfType<PieSeries>()
                .FirstOrDefault(s => ReferenceEquals(s.Tag, item) || (s.Values != null && s.Values.Cast<object>().Contains(item)));

            if (seriesToRemove != null)
            {
                BindingOperations.ClearAllBindings(seriesToRemove);
                PieChartInvestments.Remove(seriesToRemove);
            }
        }

        private void ExecuteRemove(InvestmentsListModel itemToRemove)
        {
            if (itemToRemove != null && Investments.Contains(itemToRemove))
            {
                Investments.Remove(itemToRemove);
                RemoveInvestmentFromChart(itemToRemove);
            }
        }
    }
}
