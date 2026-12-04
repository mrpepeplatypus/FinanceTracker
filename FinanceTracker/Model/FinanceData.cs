using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace FinanceTracker.Model
{
        public class FinanceItemDto
        {
            public string Name { get; set; } = string.Empty;
            public decimal Value { get; set; }
            public DateTime? LastEdited { get; set; }
            public string? ColorHex { get; set; }
        }

        public class FinanceDataDto
        {
            public List<FinanceItemDto> Incomes { get; set; } = new();
            public List<FinanceItemDto> Spendings { get; set; } = new();
        }
}
