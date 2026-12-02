using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace FinanceTracker.Model
{
    public class InvestmentModel : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private string _name = string.Empty;
        private string _ticker = string.Empty;
        private string _category = "ETFs";
        private bool _useUnitTracking;
        private decimal _quantity;
        private decimal _averageBuyPrice;
        private decimal _currentUnitPrice;
        private decimal _investedAmount;
        private decimal _currentValue;
        private decimal _dividendsReceived;
        private string _goalName = string.Empty;
        private string _notes = string.Empty;
        private Brush? _color;
        private DateTime _lastEdited = DateTime.Now;
        private double _portfolioWeight;

        public string Name
        {
            get => _name;
            set
            {
                if (_name != value)
                {
                    _name = value;
                    OnPropertyChanged();
                }
            }
        }

        public string Ticker
        {
            get => _ticker;
            set
            {
                if (_ticker != value)
                {
                    _ticker = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(HasTicker));
                }
            }
        }

        public bool HasTicker => !string.IsNullOrWhiteSpace(Ticker);

        public string Category
        {
            get => _category;
            set
            {
                if (_category != value)
                {
                    _category = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool UseUnitTracking
        {
            get => _useUnitTracking;
            set
            {
                if (_useUnitTracking != value)
                {
                    _useUnitTracking = value;
                    if (_useUnitTracking)
                    {
                        SyncTotalsFromUnits();
                    }

                    OnPropertyChanged();
                    OnPropertyChanged(nameof(DisplaySubtitle));
                }
            }
        }

        public decimal Quantity
        {
            get => _quantity;
            set
            {
                if (_quantity != value)
                {
                    _quantity = value;
                    OnPropertyChanged();
                    if (UseUnitTracking)
                    {
                        SyncTotalsFromUnits();
                    }

                    OnPropertyChanged(nameof(DisplaySubtitle));
                }
            }
        }

        public decimal AverageBuyPrice
        {
            get => _averageBuyPrice;
            set
            {
                if (_averageBuyPrice != value)
                {
                    _averageBuyPrice = value;
                    OnPropertyChanged();
                    if (UseUnitTracking)
                    {
                        SyncTotalsFromUnits();
                    }

                    OnPropertyChanged(nameof(DisplaySubtitle));
                }
            }
        }

        public decimal CurrentUnitPrice
        {
            get => _currentUnitPrice;
            set
            {
                if (_currentUnitPrice != value)
                {
                    _currentUnitPrice = value;
                    OnPropertyChanged();
                    if (UseUnitTracking)
                    {
                        SyncTotalsFromUnits();
                    }

                    OnPropertyChanged(nameof(DisplaySubtitle));
                }
            }
        }

        public decimal InvestedAmount
        {
            get => _investedAmount;
            set
            {
                if (_investedAmount != value)
                {
                    _investedAmount = value;
                    LastEdited = DateTime.Now;
                    OnPropertyChanged();
                    NotifyPerformanceChanged();
                }
            }
        }

        public decimal CurrentValue
        {
            get => _currentValue;
            set
            {
                if (_currentValue != value)
                {
                    _currentValue = value;
                    LastEdited = DateTime.Now;
                    OnPropertyChanged();
                    NotifyPerformanceChanged();
                }
            }
        }

        public decimal DividendsReceived
        {
            get => _dividendsReceived;
            set
            {
                if (_dividendsReceived != value)
                {
                    _dividendsReceived = value;
                    LastEdited = DateTime.Now;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(HasDividends));
                }
            }
        }

        public bool HasDividends => DividendsReceived > 0;

        public string GoalName
        {
            get => _goalName;
            set
            {
                if (_goalName != value)
                {
                    _goalName = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(HasGoal));
                }
            }
        }

        public bool HasGoal => !string.IsNullOrWhiteSpace(GoalName);

        public string Notes
        {
            get => _notes;
            set
            {
                if (_notes != value)
                {
                    _notes = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(DisplaySubtitle));
                }
            }
        }

        public Brush? Color
        {
            get => _color;
            set
            {
                if (_color != value)
                {
                    _color = value;
                    OnPropertyChanged();
                }
            }
        }

        public DateTime LastEdited
        {
            get => _lastEdited;
            set
            {
                if (_lastEdited != value)
                {
                    _lastEdited = value;
                    OnPropertyChanged();
                }
            }
        }

        public double PortfolioWeight
        {
            get => _portfolioWeight;
            set
            {
                if (Math.Abs(_portfolioWeight - value) > 0.001)
                {
                    _portfolioWeight = value;
                    OnPropertyChanged();
                }
            }
        }

        public decimal ProfitLoss => CurrentValue - InvestedAmount;

        public decimal ProfitPercent => InvestedAmount > 0 ? (ProfitLoss / InvestedAmount) * 100m : 0m;

        public bool IsProfit => ProfitLoss >= 0;

        public string ProfitDisplay
        {
            get
            {
                string sign = ProfitLoss >= 0 ? "+" : "-";
                decimal absLoss = Math.Abs(ProfitLoss);
                decimal absPct = Math.Abs(ProfitPercent);
                return $"{sign}${absLoss:N2} ({sign}{absPct:N1}%)";
            }
        }

        public string DisplaySubtitle
        {
            get
            {
                if (UseUnitTracking)
                {
                    return $"{Quantity:0.####} units · Avg ${AverageBuyPrice:N2} → ${CurrentUnitPrice:N2}";
                }

                return string.IsNullOrWhiteSpace(Notes) ? "Direct value tracking" : Notes;
            }
        }

        private void SyncTotalsFromUnits()
        {
            InvestedAmount = Math.Round(Quantity * AverageBuyPrice, 2);
            CurrentValue = Math.Round(Quantity * CurrentUnitPrice, 2);
        }

        private void NotifyPerformanceChanged()
        {
            OnPropertyChanged(nameof(ProfitLoss));
            OnPropertyChanged(nameof(ProfitPercent));
            OnPropertyChanged(nameof(IsProfit));
            OnPropertyChanged(nameof(ProfitDisplay));
        }

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
