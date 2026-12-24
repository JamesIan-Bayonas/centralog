using System.Collections.Generic;

namespace CentraLog.Core.DTOs
{
    public record UrgentAsset(int AssetId, string Name, string Reason, DateTime? DueUtc);

    public class DashboardSummaryDto
    {
        public int TotalAssetCount { get; set; }
        public decimal TotalSystemValue { get; set; }
        public int ActiveCount { get; set; }
        public int InMaintenanceCount { get; set; }
        public List<UrgentAsset> UrgentAssets { get; set; } = new();
        public int UrgentAlertCount => UrgentAssets.Count;
        public int DisposedCount { get; set; }

        // Quick key-value pairing to render pie charts on the frontend easily
        public Dictionary<string, int> CategoryDistribution { get; set; } = new();
    }
}
