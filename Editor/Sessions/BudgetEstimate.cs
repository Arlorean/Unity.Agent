using System;
using System.Linq;

namespace UnityAgent
{
    /// <summary>
    /// How much of the monthly AI budget is left. Anthropic has no API to read a Console organization's
    /// credit balance or spend limit with a normal key, so this adds up the cost of answers recorded on this
    /// computer (every project in the shared session store) since the last renewal day, against the budget
    /// the project owner enters in Project Settings.
    /// </summary>
    public struct BudgetEstimate
    {
        public bool HasBudget;
        public double Budget;
        public double Spent;
        public DateTime PeriodStart;
        public DateTime Renews;

        public static BudgetEstimate Compute() => Compute(AssistantSettings.Instance.monthlyBudgetUsd, AssistantSettings.Instance.budgetRenewDay, DateTime.UtcNow);

        public static BudgetEstimate Compute(double budget, int renewDay, DateTime nowUtc)
        {
            var (start, next) = Period(renewDay, nowUtc);
            var b = new BudgetEstimate { HasBudget = budget > 0, Budget = budget, PeriodStart = start, Renews = next };
            if (!b.HasBudget) return b;
            b.Spent = SessionCatalog.AllSessions()
                .SelectMany(s => s.items)
                .Where(i => i.kind == SessionSchema.KindUser && i.stats != null && i.stats.costUsd > 0 && SessionSchema.ParseTime(i.time) >= start)
                .Sum(i => i.stats.costUsd);
            return b;
        }

        /// <summary>The current budget period: from the last renewal day up to (not including) the next one.</summary>
        public static (DateTime start, DateTime next) Period(int renewDay, DateTime nowUtc)
        {
            renewDay = Math.Max(1, Math.Min(28, renewDay));
            var thisMonth = new DateTime(nowUtc.Year, nowUtc.Month, renewDay, 0, 0, 0, DateTimeKind.Utc);
            var start = nowUtc >= thisMonth ? thisMonth : thisMonth.AddMonths(-1);
            return (start, start.AddMonths(1));
        }
    }
}
