using System;
using NUnit.Framework;

namespace UnityAgent.Tests
{
    public class BudgetTests
    {
        [Test]
        public void Period_RenewsOnTheGivenDay()
        {
            var (start, next) = BudgetEstimate.Period(15, new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc));
            Assert.AreEqual(new DateTime(2026, 11, 15, 0, 0, 0, DateTimeKind.Utc), start);
            Assert.AreEqual(new DateTime(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc), next);

            (start, next) = BudgetEstimate.Period(1, new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc));
            Assert.AreEqual(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), start);
            Assert.AreEqual(new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc), next);
        }

        [Test]
        public void Period_ClampsTheDay()
        {
            var (start, _) = BudgetEstimate.Period(31, new DateTime(2026, 3, 30, 0, 0, 0, DateTimeKind.Utc));
            Assert.AreEqual(28, start.Day);
        }

        [Test]
        public void NoBudget_IsNotShown()
        {
            Assert.IsFalse(BudgetEstimate.Compute(0, 1, DateTime.UtcNow).HasBudget);
        }
    }
}
