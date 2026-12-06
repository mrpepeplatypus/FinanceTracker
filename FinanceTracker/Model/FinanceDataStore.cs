using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Text.Json;
using System.IO;

namespace FinanceTracker.Model
{
    public static class FinanceDataStore
    {
        private static readonly string DataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "FinanceTracker");

        private static readonly string DataFilePath =
            Path.Combine(DataDirectory, "data.json");

        private static readonly JsonSerializerOptions JsonOptions =
            new()
            {
                WriteIndented = true,
            };
        private static FinanceDataDto? _cache;

        public static List<IncomeListModel> LoadIncomes()
        {
            var today = DateTime.Today;
            return LoadIncomes(today.Year, today.Month);
        }

        public static List<IncomeListModel> LoadIncomes(int year, int month)
        {
            var data = LoadOrCreateData();
            string key = GetMonthKey(year, month);

            if (!data.IncomesByMonth.TryGetValue(key, out var items))
            {
                return new List<IncomeListModel>();
            }

            return items
                .Select(dto => new IncomeListModel(dto.Name, dto.Value, dto.LastEdited, FromHex(dto.ColorHex)))
                .ToList();
        }

        public static List<SpendingsListModel> LoadSpendings()
        {
            var today = DateTime.Today;
            return LoadSpendings(today.Year, today.Month);
        }

        public static List<SpendingsListModel> LoadSpendings(int year, int month)
        {
            var data = LoadOrCreateData();
            string key = GetMonthKey(year, month);

            if (!data.SpendingsByMonth.TryGetValue(key, out var items))
            {
                return new List<SpendingsListModel>();
            }

            return items
                .Select(dto => new SpendingsListModel(dto.Name, dto.Value, dto.LastEdited, FromHex(dto.ColorHex)))
                .ToList();
        }

        public static void SaveIncomes(IEnumerable<IncomeListModel> incomes)
        {
            var today = DateTime.Today;
            SaveIncomes(today.Year, today.Month, incomes);
        }

        public static void SaveIncomes(int year, int month, IEnumerable<IncomeListModel> incomes)
        {
            var data = LoadOrCreateData();
            data.IncomesByMonth[GetMonthKey(year, month)] = incomes
                .Select(item => new FinanceItemDto
                {
                    Name = item.Name,
                    Value = item.Value,
                    LastEdited = item.LastEdited,
                    ColorHex = ToHex(item.Color)
                })
                .ToList();

            WriteData(data);
        }

        public static void SaveSpendings(IEnumerable<SpendingsListModel> spendings)
        {
            var today = DateTime.Today;
            SaveSpendings(today.Year, today.Month, spendings);
        }

        public static void SaveSpendings(int year, int month, IEnumerable<SpendingsListModel> spendings)
        {
            var data = LoadOrCreateData();
            data.SpendingsByMonth[GetMonthKey(year, month)] = spendings
                .Select(item => new FinanceItemDto
                {
                    Name = item.Name,
                    Value = item.Value,
                    LastEdited = item.LastEdited,
                    ColorHex = ToHex(item.Color)
                })
                .ToList();

            WriteData(data);
        }

        private static FinanceDataDto LoadOrCreateData()
        {
            if (_cache != null)
            {
                return _cache;
            }

            if (File.Exists(DataFilePath))
            {
                try
                {
                    string json = File.ReadAllText(DataFilePath);
                    var loaded =
                    JsonSerializer.Deserialize<FinanceDataDto>(json);
                    if (loaded != null)
                    {
                        loaded.Incomes ??= new();
                        loaded.IncomesByMonth ??= new();
                        loaded.Spendings ??= new();
                        loaded.SpendingsByMonth ??= new();

                        // Migrate legacy flat entries into the current month.
                        var today = DateTime.Today;
                        string currentMonthKey = GetMonthKey(today.Year, today.Month);

                        if (loaded.IncomesByMonth.Count == 0 && loaded.Incomes.Count > 0)
                        {
                            loaded.IncomesByMonth[currentMonthKey] = loaded.Incomes;
                            loaded.Incomes = new();
                        }

                        if (loaded.SpendingsByMonth.Count == 0 && loaded.Spendings.Count > 0)
                        {
                            loaded.SpendingsByMonth[currentMonthKey] = loaded.Spendings;
                            loaded.Spendings = new();
                        }

                        _cache = loaded;
                        return _cache;
                    }
                }
                catch
                {
                    // default/
                }
            }

            _cache = CreateDefaultData();
            return _cache;
        }

        private static void WriteData(FinanceDataDto data)
        {
            Directory.CreateDirectory(DataDirectory);

            string json = JsonSerializer.Serialize(data,
            JsonOptions);
            string tempPath = DataFilePath + ".tmp";

            File.WriteAllText(tempPath, json);
            File.Move(tempPath, DataFilePath, overwrite: true);
        }


        private static FinanceDataDto CreateDefaultData()
        {
            var today = DateTime.Today;

            return new FinanceDataDto
            {
                IncomesByMonth = new Dictionary<string, List<FinanceItemDto>>
                    {
                        [GetMonthKey(today.Year, today.Month)] = new List<FinanceItemDto>
                        {
                            new() { Name = "Job" },
                            new() { Name = "Freelancing" }
                        }
                    },
                SpendingsByMonth = new Dictionary<string, List<FinanceItemDto>>
                    {
                        [GetMonthKey(today.Year, today.Month)] = new List<FinanceItemDto>
                        {
                            new() { Name = "Rent" },
                            new() { Name = "Groceries" }
                        }
                    }
            };
        }

        private static string GetMonthKey(int year, int month) => $"{year:D4}-{month:D2}";

        private static string? ToHex(Brush? brush)
        {
            if (brush is SolidColorBrush solid)
            {
                var c = solid.Color;
                return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            }

            return null;
        }

        private static Brush? FromHex(string? hex)
        {
            if (string.IsNullOrWhiteSpace(hex))
            {
                return null;
            }

            try
            {
                var brush = (SolidColorBrush)new
                BrushConverter().ConvertFromString(hex)!;
                brush.Freeze();
                return brush;
            }
            catch
            {
                return null;
            }
        }
    }
    }

