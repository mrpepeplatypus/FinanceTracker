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
            var data = LoadOrCreateData();
            return data.Incomes
                .Select(dto => new IncomeListModel(dto.Name,
                dto.Value, dto.LastEdited, FromHex(dto.ColorHex))).ToList();
        }

        public static List<SpendingsListModel> LoadSpendings()
        {
            var data = LoadOrCreateData();
            return data.Spendings
                .Select(dto => new SpendingsListModel(dto.Name, dto.Value, dto.LastEdited, FromHex(dto.ColorHex)))
                .ToList();
        }

        public static void SaveIncomes(IEnumerable<IncomeListModel> incomes)
        {
            var data = LoadOrCreateData();
            data.Incomes = incomes
            .Select(item => new FinanceItemDto
             {
                Name = item.Name,
                Value = item.Value,
                LastEdited = item.LastEdited,
                ColorHex = ToHex(item.Color),
             })
                .ToList();
            WriteData(data);
        }

        public static void SaveSpendings(IEnumerable<SpendingsListModel> spendings)
        {
            var data = LoadOrCreateData();
            data.Spendings = spendings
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
                        loaded.Spendings ??= new();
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
            return new FinanceDataDto
            {
                Incomes = new List<FinanceItemDto>
                    {
                        new() { Name = "Job" },
                        new() { Name = "Freelancing" }
                    },
                Spendings = new List<FinanceItemDto>
                    {
                        new() { Name = "Rent" },
                        new() { Name = "Groceries" }
                    }
            };
        }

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

