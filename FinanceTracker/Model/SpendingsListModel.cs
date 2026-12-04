using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace FinanceTracker.Model
{
    public class SpendingsListModel : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private readonly Stack<(decimal Value, DateTime? LastEdited)> _history = new();
        private decimal _value;
        private string _name = string.Empty;
        private string _amountToAdd = string.Empty;
        private Brush? _color;
        private DateTime? _lastEdited;

        public SpendingsListModel()
        {
        }

        public SpendingsListModel(string name, decimal value, DateTime? lastEdited, Brush? color)
        {
            Name = name;
            Value = value;
            LastEdited = lastEdited;
            Color = color;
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

        public decimal Value
        {
            get => _value;
            private set
            {
                if (_value != value)
                {
                    _value = value;
                    OnPropertyChanged();
                }
            }
        }

        public string AmountToAdd
        {
            get => _amountToAdd;
            set
            {
                if (_amountToAdd != value)
                {
                    _amountToAdd = value;
                    OnPropertyChanged();
                }
            }
        }

        public DateTime? LastEdited
        {
            get => _lastEdited;
            private set
            {
                if (_lastEdited != value)
                {
                    _lastEdited = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool CanUndo => _history.Count > 0;

        public void AddValue(decimal amount)
        {
            if (amount <= 0)
            {
                return;
            }

            _history.Push((_value, _lastEdited));
            Value += amount;
            LastEdited = DateTime.Now;
            AmountToAdd = string.Empty;
            OnPropertyChanged(nameof(CanUndo));
        }

        public bool Undo()
        {
            if (_history.Count == 0)
            {
                return false;
            }

            var (previousValue, previousLastEdited) = _history.Pop();
            Value = previousValue;
            LastEdited = previousLastEdited;
            OnPropertyChanged(nameof(CanUndo));
            return true;
        }

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
