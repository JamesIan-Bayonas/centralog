using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using CentraLog.Core.Domain.Entities;
using CentraLog.Core.Domain.Enums;
using CentraLog.Core.DTOs;
using CentraLog.Core.Interfaces;
using CentraLog.Infrastructure.Data;
using CentraLog.Infrastructure.Services.Depreciation;

namespace CentraLog.Infrastructure.Services
{
    public class AssetService : IAssetService
    {
        private readonly ApplicationDbContext _context;

        public AssetService(ApplicationDbContext context)
        {
            _context = context;
        }

        public decimal CalculateDepreciatedValue(Asset asset, List<MaintenanceLog> logs)
        {
            IDepreciationStrategy strategy = asset.DepreciationMethod switch
            {
                DepreciationAlgorithm.DoubleDeclining => new DoubleDecliningStrategy(),
                DepreciationAlgorithm.StraightLine or _ => new StraightLineStrategy()
            };

            return strategy.CalculateBookValue(asset, logs, DateTime.UtcNow.Date);
        }

        public async Task<DashboardSummaryDto> GetDashboardSummaryAsync(CancellationToken cancellationToken = default)
        {
            var assets = await _context.Assets
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            // The dashboard is an inventory summary, so its value must be the recorded
            // procurement total. Depreciated book value is time-dependent and belongs in
            // the financial ledger; using it here made an unchanged inventory appear to
            // have a different price when users opened the dashboard at different times.
            decimal totalRecordedSystemValue = assets.Where(asset => asset.LifecycleState != LifecycleState.Disposed)
                .Sum(asset => asset.ProcurementCost);

            var distribution = assets
                .GroupBy(a => a.CategoryTag)
                .ToDictionary(g => g.Key, g => g.Count());

            var now = DateTime.UtcNow;
            var urgent = assets.Where(a => a.LifecycleState != LifecycleState.Disposed &&
                    (a.IsMaintenanceFlagged ||
                     (a.LifecycleState == LifecycleState.InMaintenance && a.NextServiceDate <= now)))
                .OrderBy(a => a.NextServiceDate)
                .Select(a => new UrgentAsset(a.Id, a.Name,
                    a.LifecycleState == LifecycleState.InMaintenance
                        ? "In Repair Loop" : "Service flagged",
                    a.NextServiceDate is DateTime due && due <= now
                        ? DateTime.SpecifyKind(due, DateTimeKind.Utc) : null))
                .ToList();

            return new DashboardSummaryDto
            {
                TotalAssetCount = assets.Count,
                TotalSystemValue = totalRecordedSystemValue,
                ActiveCount = assets.Count(a => a.LifecycleState == LifecycleState.Active),
                // Repairs and overdue-maintenance alerts are distinct operational
                // conditions. Keep each count separate so the dashboard labels are
                // unambiguous and an asset matching both conditions is visible in both.
                InMaintenanceCount = assets.Count(a => a.LifecycleState == LifecycleState.InMaintenance),
                UrgentAssets = urgent,
                DisposedCount = assets.Count(a => a.LifecycleState == LifecycleState.Disposed),
                CategoryDistribution = distribution
            };
        }

        public async Task<bool> ExecuteBulkTransferAsync(BulkTransferRequestDto dto, int adminUserId, CancellationToken cancellationToken = default)
        {
            var strategy = _context.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
                try
                {
                    var timestamp = DateTime.UtcNow;

                    foreach (var assetId in dto.AssetIds)
                    {
                        var asset = await _context.Assets.FirstOrDefaultAsync(a => a.Id == assetId, cancellationToken);
                        if (asset == null) throw new KeyNotFoundException($"Transfer rejected: Asset {assetId} missing.");
                        if (asset.LifecycleState == LifecycleState.Disposed || asset.LifecycleState == LifecycleState.InMaintenance)
                        {
                            await transaction.RollbackAsync(cancellationToken);
                            throw new InvalidOperationException($"Transfer rejected: Asset {asset.Id} is un-relocatable.");
                        }

                        var auditLog = new AuditLog
                        {
                            AssetId = asset.Id,
                            OldRoomId = asset.RoomId,
                            NewRoomId = dto.DestinationRoomId,
                            OldCustodianId = asset.CustodianId,
                            NewCustodianId = dto.NewCustodianId,
                            ModifiedByUserId = adminUserId,
                            Timestamp = timestamp,
                            ChangeSummary = "Custodian handoff and room relocation"
                        };

                        asset.RoomId = dto.DestinationRoomId;
                        asset.CustodianId = dto.NewCustodianId;
                        asset.UpdatedAt = timestamp;

                        await _context.AuditLogs.AddAsync(auditLog, cancellationToken);
                    }

                    await _context.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    return true;
                }
                catch (DbUpdateException)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    throw new TimeoutException("Database deadlock encountered.");
                }
                catch (Exception)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    throw;
                }
            });
        }

        public async Task<bool> InitiateMaintenanceAsync(int assetId, InitiateMaintenanceCommandDto dto, int adminUserId, CancellationToken cancellationToken = default)
        {
            var strategy = _context.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
                try
                {
                    var asset = await _context.Assets.FirstOrDefaultAsync(a => a.Id == assetId, cancellationToken);
                    if (asset == null) throw new KeyNotFoundException($"Asset {assetId} missing.");
                    if (asset.LifecycleState == LifecycleState.InMaintenance || asset.LifecycleState == LifecycleState.Disposed)
                    {
                        throw new InvalidOperationException("Asset cannot enter repairs.");
                    }

                    var timestamp = DateTime.UtcNow;
                    var maintenanceLog = new MaintenanceLog
                    {
                        AssetId = asset.Id,
                        StartTime = timestamp,
                        PerformedByUserId = adminUserId,
                        ResolutionNotes = dto.IssueDescription,
                        RepairCost = 0.00m
                    };

                    var previous = asset.LifecycleState;
                    asset.LifecycleState = LifecycleState.InMaintenance;
                    asset.IsMaintenanceFlagged = false;
                    asset.UpdatedAt = timestamp;

                    await _context.MaintenanceLogs.AddAsync(maintenanceLog, cancellationToken);
                    await _context.AuditLogs.AddAsync(new AuditLog
                    {
                        AssetId = asset.Id,
                        OldRoomId = asset.RoomId,
                        NewRoomId = asset.RoomId,
                        OldCustodianId = asset.CustodianId,
                        NewCustodianId = asset.CustodianId,
                        ModifiedByUserId = adminUserId,
                        Timestamp = timestamp,
                        ChangeSummary = $"Maintenance started · Status: {StatusLabel(previous)} → In Repair Loop"
                    }, cancellationToken);
                    await _context.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    return true;
                }
                catch (Exception)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    throw;
                }
            });
        }

        public async Task<bool> DisposeAssetAsync(int assetId, DisposeAssetCommandDto dto, int adminUserId, CancellationToken cancellationToken = default)
        {
            var strategy = _context.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
                try
                {
                    var asset = await _context.Assets.FirstOrDefaultAsync(a => a.Id == assetId, cancellationToken);
                    if (asset == null) throw new KeyNotFoundException($"Asset #{assetId} does not exist in relational records.");

                    if (asset.LifecycleState == LifecycleState.Disposed)
                    {
                        throw new InvalidOperationException($"Decommission Rejected: Asset #{assetId} has already been retired/disposed.");
                    }

                    if (asset.LifecycleState == LifecycleState.InMaintenance)
                    {
                        throw new InvalidOperationException($"Decommission Rejected: Asset #{assetId} is currently locked in an active repair loop. Resolve maintenance prior to retirement.");
                    }

                    var timestamp = DateTime.UtcNow;

                    var previous = asset.LifecycleState;
                    asset.LifecycleState = LifecycleState.Disposed;
                    asset.IsStickerQueued = false;
                    asset.SalvageValue = dto.ScrapRecoveryValue;
                    asset.UpdatedAt = timestamp;

                    var auditLog = new AuditLog
                    {
                        AssetId = asset.Id,
                        OldRoomId = asset.RoomId,
                        NewRoomId = asset.RoomId,
                        OldCustodianId = asset.CustodianId,
                        NewCustodianId = asset.CustodianId,
                        ModifiedByUserId = adminUserId,
                        Timestamp = timestamp,
                        ChangeSummary = $"Asset decommissioned · Status: {StatusLabel(previous)} → Disposed"
                    };

                    await _context.AuditLogs.AddAsync(auditLog, cancellationToken);
                    await _context.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    return true;
                }
                catch (Exception)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    throw;
                }
            });
        }

        public async Task<Asset> GetAssetByIdAsync(int id, CancellationToken cancellationToken = default)
        {
            var asset = await _context.Assets.FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
            if (asset == null) throw new KeyNotFoundException($"Asset with ID {id} does not exist.");
            return asset;
        }

        public async Task<PagedResult<Asset>> GetFilteredAssetsAsync(GetAssetsQueryFilterDto filter, CancellationToken cancellationToken = default)
        {
            var query = _context.Assets.AsQueryable();
            if (!string.IsNullOrEmpty(filter.SearchTerm))
            {
                query = query.Where(a => a.Name.Contains(filter.SearchTerm) || a.CategoryTag.Contains(filter.SearchTerm));
            }

            if (filter.LifecycleState is int state)
                query = query.Where(a => a.LifecycleState == (LifecycleState)state);
            if (!string.IsNullOrEmpty(filter.CategoryTag))
                query = query.Where(a => a.CategoryTag == filter.CategoryTag);

            int totalCount = await query.CountAsync(cancellationToken);
            var items = await query.OrderBy(a => a.Id).Skip((filter.PageNumber - 1) * filter.PageSize)
                                   .Take(filter.PageSize)
                                   .ToListAsync(cancellationToken);

            return new PagedResult<Asset>(items, totalCount, filter.PageNumber, filter.PageSize);
        }

        public async Task<AssetHistoryDto> GetAssetHistoryAsync(int assetId, CancellationToken cancellationToken = default)
        {
            var asset = await _context.Assets.FirstOrDefaultAsync(a => a.Id == assetId, cancellationToken);
            if (asset == null)
            {
                throw new KeyNotFoundException($"History lookup rejected: Asset ID {assetId} does not exist in relational nodes.");
            }

            var rawLogs = await _context.AuditLogs
                .Where(log => log.AssetId == assetId)
                .OrderByDescending(log => log.Timestamp)
                .ToListAsync(cancellationToken);

            var enrichedEntries = new List<AuditLogTimelineEntryDto>();
            var allUsers = await _context.Users.ToDictionaryAsync(u => u.Id, u => u.Username, cancellationToken);

            foreach (var log in rawLogs)
            {
                string oldRoomName = log.OldRoomId == 101 ? "Room 101 (Admin Office)" :
                                     log.OldRoomId == 202 ? "Room 202 (Server Room)" :
                                     log.OldRoomId == 303 ? "Room 303 (Laboratory)" : $"Room #{log.OldRoomId}";

                string newRoomName = log.NewRoomId == 101 ? "Room 101 (Admin Office)" :
                                     log.NewRoomId == 202 ? "Room 202 (Server Room)" :
                                     log.NewRoomId == 303 ? "Room 303 (Laboratory)" : $"Room #{log.NewRoomId}";

                string oldCustodianName = log.OldCustodianId == 1 ? "Custodian #1 (Systems Lead)" :
                                          log.OldCustodianId == 2 ? "Custodian #2 (Network Admin)" : $"Custodian #{log.OldCustodianId}";

                string newCustodianName = log.NewCustodianId == 1 ? "Custodian #1 (Systems Lead)" :
                                          log.NewCustodianId == 2 ? "Custodian #2 (Network Admin)" : $"Custodian #{log.NewCustodianId}";

                allUsers.TryGetValue(log.ModifiedByUserId, out var operatorName);

                enrichedEntries.Add(new AuditLogTimelineEntryDto
                {
                    LogId = log.Id,
                    OldRoomId = log.OldRoomId,
                    OldRoomName = oldRoomName,
                    NewRoomId = log.NewRoomId,
                    NewRoomName = newRoomName,
                    OldCustodianId = log.OldCustodianId,
                    OldCustodianName = oldCustodianName,
                    NewCustodianId = log.NewCustodianId,
                    NewCustodianName = newCustodianName,
                    ModifiedByUserId = log.ModifiedByUserId,
                    OperatorUsername = operatorName ?? "System Automated Daemon",
                    Timestamp = DateTime.SpecifyKind(log.Timestamp, DateTimeKind.Utc),
                    ChangeSummary = GetAuditChangeSummary(log)
                });
            }

            return new AssetHistoryDto
            {
                AssetId = asset.Id,
                AssetName = asset.Name,
                TimelineEntries = enrichedEntries
            };
        }

        public async Task<List<AuditLogEntryDto>> GetAuditLogAsync(CancellationToken cancellationToken = default)
        {
            var logs = await _context.AuditLogs
                .AsNoTracking()
                .OrderByDescending(log => log.Timestamp)
                .ToListAsync(cancellationToken);
            var assets = await _context.Assets.AsNoTracking()
                .ToDictionaryAsync(asset => asset.Id, cancellationToken);
            var users = await _context.Users.AsNoTracking()
                .ToDictionaryAsync(user => user.Id, user => user.Username, cancellationToken);

            return logs.Select(log =>
            {
                assets.TryGetValue(log.AssetId, out var asset);
                users.TryGetValue(log.ModifiedByUserId, out var operatorUsername);

                return new AuditLogEntryDto
                {
                    LogId = log.Id,
                    AssetId = log.AssetId,
                    AssetName = asset?.Name ?? $"Asset #{log.AssetId}",
                    OldRoomId = log.OldRoomId,
                    OldRoomName = GetRoomName(log.OldRoomId),
                    NewRoomId = log.NewRoomId,
                    NewRoomName = GetRoomName(log.NewRoomId),
                    OldCustodianId = log.OldCustodianId,
                    OldCustodianName = GetCustodianName(log.OldCustodianId),
                    NewCustodianId = log.NewCustodianId,
                    NewCustodianName = GetCustodianName(log.NewCustodianId),
                    ModifiedByUserId = log.ModifiedByUserId,
                    OperatorUsername = operatorUsername ?? "System Automated Daemon",
                    Timestamp = DateTime.SpecifyKind(log.Timestamp, DateTimeKind.Utc),
                    ChangeSummary = GetAuditChangeSummary(log)
                };
            }).ToList();
        }

        private static string GetAuditChangeSummary(AuditLog log)
        {
            var generic = string.IsNullOrWhiteSpace(log.ChangeSummary) || log.ChangeSummary == "Asset record changed";
            if (!generic && log.ChangeSummary != "Custodian handoff and room relocation")
                return log.ChangeSummary;

            var handoff = log.OldCustodianId != log.NewCustodianId;
            var moved = log.OldRoomId != log.NewRoomId;
            if (handoff && moved) return "Custodian handoff and room relocation";
            if (handoff) return "Custodian handoff";
            if (moved) return "Room relocation";
            return generic ? "Legacy record: change details unavailable"
                : "Assignment confirmed (same room and custodian)";
        }

        private static string StatusLabel(LifecycleState state) =>
            state switch
            {
                LifecycleState.InMaintenance => "In Repair Loop",
                LifecycleState.Depreciated => "Fully Depreciated",
                _ => state.ToString()
            };

        private static string AuditValue(object? value) => value switch
        {
            DateTime date => date.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF"),
            null or "" => "(blank)",
            _ => value.ToString() ?? "(blank)"
        };

        private static string AuditChange(string label, string before, string after)
        {
            // Reserve space for the row heading, field label and separator in ChangeSummary.
            const int pairBudget = 440;
            if (before.Length + after.Length <= pairBudget)
                return $"{label}: {before} → {after}";

            int first = 0;
            while (first < before.Length && first < after.Length && before[first] == after[first])
                first++;

            // Use the same context on both sides, including changes near the end of long values.
            int start = Math.Max(0, first - 48);
            if (start > 0 && char.IsLowSurrogate(before[start])) start--;
            string Excerpt(string text)
            {
                int end = Math.Min(text.Length, start + 200);
                if (end < text.Length && char.IsHighSurrogate(text[end - 1])) end--;
                return (start > 0 ? "…" : "") + text[start..end] + (end < text.Length ? "…" : "");
            }

            return $"{label}: {Excerpt(before)} → {Excerpt(after)}";
        }

        private static IEnumerable<string> AuditSummaries(IEnumerable<string> changes)
        {
            const string heading = "Asset details updated: ";
            const int columnLimit = 500;
            string row = heading;
            foreach (var change in changes)
            {
                if (row.Length + 2 + change.Length > columnLimit)
                {
                    yield return row;
                    row = heading;
                }
                if (row.Length > heading.Length) row += "; ";
                row += change;
            }
            if (row.Length > heading.Length) yield return row;
        }

        private static string GetRoomName(int roomId) => roomId switch
        {
            101 => "Room 101 (Admin Office)",
            202 => "Room 202 (Server Room)",
            303 => "Room 303 (Laboratory)",
            _ => $"Room #{roomId}"
        };

        private static string GetCustodianName(int custodianId) => custodianId switch
        {
            1 => "Custodian #1 (Systems Lead)",
            2 => "Custodian #2 (Network Admin)",
            _ => $"Custodian #{custodianId}"
        };

        public async Task<DepreciationLedgerReportDto> GetDepreciationLedgerReportAsync(CancellationToken cancellationToken = default)
        {
            var assets = await _context.Assets.ToListAsync(cancellationToken);
            var allMaintenanceLogs = await _context.MaintenanceLogs.ToListAsync(cancellationToken);

            var report = new DepreciationLedgerReportDto
            {
                GeneratedAt = DateTime.UtcNow,
                TotalHistoricalCost = 0.00m,
                TotalCurrentBookValue = 0.00m
            };

            foreach (var asset in assets)
            {
                decimal currentBookValue = CalculateDepreciatedValue(asset, allMaintenanceLogs);
                decimal accumulatedDepreciation = asset.ProcurementCost - currentBookValue;

                report.TotalHistoricalCost += asset.ProcurementCost;
                if (asset.LifecycleState != LifecycleState.Disposed)
                    report.TotalCurrentBookValue += currentBookValue;

                report.Rows.Add(new LedgerAssetRowDto
                {
                    AssetId = asset.Id,
                    AssetName = asset.Name,
                    CategoryTag = asset.CategoryTag,
                    DepreciationMethod = asset.DepreciationMethod == DepreciationAlgorithm.DoubleDeclining
                        ? "Double-Declining Balance"
                        : "Straight-Line",
                    HistoricalCost = asset.ProcurementCost,
                    AccumulatedDepreciation = accumulatedDepreciation,
                    CurrentBookValue = currentBookValue,
                    SalvageValue = asset.SalvageValue,
                    CurrentStatus = asset.LifecycleState.ToString()
                });
            }

            return report;
        }

        public async Task<bool> ResolveMaintenanceActionAsync(int assetId, MaintenanceActionRequestDto dto, int adminUserId, CancellationToken cancellationToken = default)
        {
            var strategy = _context.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
                try
                {
                    var asset = await _context.Assets.FirstOrDefaultAsync(a => a.Id == assetId, cancellationToken);
                    if (asset == null)
                    {
                        throw new KeyNotFoundException($"Resolution rejected: Asset ID {assetId} does not exist in relational nodes.");
                    }

                    if (asset.LifecycleState != LifecycleState.InMaintenance)
                    {
                        throw new InvalidOperationException($"Resolution rejected: Asset ID {assetId} is currently in an active state of '{asset.LifecycleState}' and cannot be extracted from a non-existent repair loop.");
                    }

                    var timestamp = DateTime.UtcNow;

                    var activeLog = await _context.MaintenanceLogs
                        .Where(m => m.AssetId == assetId && m.EndTime == null)
                        .OrderByDescending(m => m.StartTime)
                        .FirstOrDefaultAsync(cancellationToken);

                    if (activeLog == null)
                    {
                        throw new InvalidOperationException($"Relational database mismatch: Asset ID {assetId} is flagged InMaintenance, but no open log profile exists.");
                    }

                    if (dto.TargetState == LifecycleState.InMaintenance)
                        throw new InvalidOperationException("Resolution must end the repair.");
                    if (dto.TargetState == LifecycleState.Disposed) asset.IsStickerQueued = false;
                    activeLog.EndTime = timestamp;
                    activeLog.ResolutionNotes = dto.ResolutionNotes.Trim();
                    activeLog.RepairCost = dto.RepairCost;
                    activeLog.PerformedByUserId = adminUserId;

                    asset.LifecycleState = dto.TargetState;
                    asset.IsMaintenanceFlagged = false;
                    asset.UpdatedAt = timestamp;

                    var auditLog = new AuditLog
                    {
                        AssetId = asset.Id,
                        OldRoomId = asset.RoomId,
                        NewRoomId = asset.RoomId,
                        OldCustodianId = asset.CustodianId,
                        NewCustodianId = asset.CustodianId,
                        ModifiedByUserId = adminUserId,
                        Timestamp = timestamp,
                        ChangeSummary = $"Maintenance resolved · Status: In Repair Loop → {StatusLabel(dto.TargetState)}"
                    };

                    await _context.AuditLogs.AddAsync(auditLog, cancellationToken);
                    await _context.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);

                    return true;
                }
                catch (DbUpdateConcurrencyException)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    throw new InvalidOperationException("This repair was already resolved. Refresh the asset.");
                }
                catch (DbUpdateException)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    throw new TimeoutException("Database connection timeout or concurrency deadlock encountered. Transaction aborted.");
                }
                catch (Exception)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    throw;
                }
            });
        }

        public async Task<bool> UpdatePropertyAsync(int assetId, UpdatePropertyCommandDto dto, int adminUserId, CancellationToken cancellationToken = default)
        {
            if (dto.ProcurementCost < 0 || dto.ProcurementCost > 100_000_000.00m)
            {
                throw new InvalidOperationException("Procurement cost cannot exceed ₱100,000,000.00.");
            }

            var asset = await _context.Assets.FirstOrDefaultAsync(a => a.Id == assetId, cancellationToken);
            if (asset == null) throw new KeyNotFoundException($"Property ID #{assetId} missing.");
            if (asset.LifecycleState == LifecycleState.Disposed)
            {
                throw new InvalidOperationException("Cannot modify retired/disposed property entries.");
            }

            var timestamp = DateTime.UtcNow;
            var changedFields = new List<string>();
            void Track(string label, object? before, object? after)
            {
                if (!Equals(before, after))
                    changedFields.Add(AuditChange(label, AuditValue(before), AuditValue(after)));
            }
            Track("Hardware name", asset.Name, dto.Name);
            Track("Property number", asset.PropertyNumber, dto.PropertyNumber ?? "");
            Track("Serial number", asset.SerialNumber, dto.SerialNumber ?? "");
            Track("Account category", asset.AccountCategory, dto.AccountCategory ?? "");
            Track("Classification", asset.CategoryTag, dto.CategoryTag ?? "");
            Track("Procurement cost", asset.ProcurementCost, dto.ProcurementCost);
            Track("Acquisition date", asset.AcquisitionDate, dto.AcquisitionDate ?? timestamp);
            Track("Description", asset.Description, dto.Description ?? "");
            Track("Image", asset.ImageUrl, dto.ImageUrl);

            asset.Name = dto.Name;
            asset.PropertyNumber = dto.PropertyNumber ?? string.Empty;
            asset.SerialNumber = dto.SerialNumber ?? string.Empty;
            asset.AccountCategory = dto.AccountCategory ?? string.Empty;
            asset.CategoryTag = dto.CategoryTag ?? string.Empty;
            asset.ProcurementCost = dto.ProcurementCost;
            asset.AcquisitionDate = dto.AcquisitionDate ?? timestamp;
            asset.Description = dto.Description ?? string.Empty;
            asset.ImageUrl = dto.ImageUrl;
            asset.UpdatedAt = timestamp;

            // Keep complete field pairs within the 500-character audit column.
            foreach (var summary in AuditSummaries(changedFields))
            {
                await _context.AuditLogs.AddAsync(new AuditLog
                {
                    AssetId = asset.Id,
                    OldRoomId = asset.RoomId,
                    NewRoomId = asset.RoomId,
                    OldCustodianId = asset.CustodianId,
                    NewCustodianId = asset.CustodianId,
                    ModifiedByUserId = adminUserId,
                    Timestamp = timestamp,
                    ChangeSummary = summary
                }, cancellationToken);
            }

            await _context.SaveChangesAsync(cancellationToken);
            return true;
        }

        public async Task<bool> UpdateCustodianAssignmentAsync(int assetId, UpdateCustodianCommandDto dto, int adminUserId, CancellationToken cancellationToken = default)
        {
            var strategy = _context.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
                try
                {
                    var asset = await _context.Assets.FirstOrDefaultAsync(a => a.Id == assetId, cancellationToken);
                    if (asset == null) throw new KeyNotFoundException($"Property ID #{assetId} missing.");
                    if (asset.LifecycleState == LifecycleState.Disposed || asset.LifecycleState == LifecycleState.InMaintenance)
                    {
                        throw new InvalidOperationException($"Property ID #{assetId} cannot be reassigned while in maintenance or disposed states.");
                    }

                    var timestamp = DateTime.UtcNow;

                    var auditLog = new AuditLog
                    {
                        AssetId = asset.Id,
                        OldRoomId = asset.RoomId,
                        NewRoomId = dto.NewRoomId,
                        OldCustodianId = asset.CustodianId,
                        NewCustodianId = dto.NewCustodianId,
                        ModifiedByUserId = adminUserId,
                        Timestamp = timestamp,
                        ChangeSummary = "Custodian handoff and room relocation"
                    };

                    asset.CustodianId = dto.NewCustodianId;
                    asset.RoomId = dto.NewRoomId;
                    asset.UpdatedAt = timestamp;

                    await _context.AuditLogs.AddAsync(auditLog, cancellationToken);
                    await _context.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    return true;
                }
                catch (Exception)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    throw;
                }
            });
        }

        public async Task<bool> ToggleStickerQueueAsync(int assetId, CancellationToken cancellationToken = default)
        {
            var asset = await _context.Assets.FirstOrDefaultAsync(a => a.Id == assetId, cancellationToken);
            if (asset == null) throw new KeyNotFoundException($"Property ID #{assetId} missing.");

            if (asset.LifecycleState == LifecycleState.Disposed)
                throw new InvalidOperationException("Disposed assets cannot be queued for printing.");

            asset.IsStickerQueued = !asset.IsStickerQueued;
            asset.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync(cancellationToken);
            return asset.IsStickerQueued;
        }

        public async Task<List<Asset>> GetStickerQueueAsync(CancellationToken cancellationToken = default)
        {
            return await _context.Assets
                .Where(a => a.IsStickerQueued && a.LifecycleState != LifecycleState.Disposed)
                .ToListAsync(cancellationToken);
        }

        public async Task<bool> VerifyInventoryAsync(int assetId, int adminUserId, CancellationToken cancellationToken = default)
        {
            var strategy = _context.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
                try
                {
                    var asset = await _context.Assets.FirstOrDefaultAsync(a => a.Id == assetId, cancellationToken);
                    if (asset == null) throw new KeyNotFoundException($"Property ID #{assetId} missing from database context.");
                    if (asset.LifecycleState == LifecycleState.Disposed)
                    {
                        throw new InvalidOperationException("Cannot record physical inventory for decommissioned property entries.");
                    }

                    var timestamp = DateTime.UtcNow;

                    var auditLog = new AuditLog
                    {
                        AssetId = asset.Id,
                        OldRoomId = asset.RoomId,
                        NewRoomId = asset.RoomId,
                        OldCustodianId = asset.CustodianId,
                        NewCustodianId = asset.CustodianId,
                        ModifiedByUserId = adminUserId,
                        Timestamp = timestamp,
                        ChangeSummary = "Inventory verified"
                    };

                    asset.UpdatedAt = timestamp;

                    await _context.AuditLogs.AddAsync(auditLog, cancellationToken);
                    await _context.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    return true;
                }
                catch (Exception)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    throw;
                }
            });
        }

        public async Task<int> ImportAssetBatchAsync(IEnumerable<ImportAssetRowDto> items, CancellationToken cancellationToken = default)
        {
            var timestamp = DateTime.UtcNow;
            var expirationTimestamp = timestamp.AddHours(2);
            var newAssets = new List<Asset>();

            const decimal MaxProcurementCost = 100_000_000.00m;
            const decimal MinProcurementCost = 1.00m;

            foreach (var item in items)
            {
                if (item.ProcurementCost < MinProcurementCost || item.ProcurementCost > MaxProcurementCost)
                {
                    throw new ArgumentException($"Procurement cost for '{item.Name}' is invalid. Values must be between ₱{MinProcurementCost:N2} and ₱{MaxProcurementCost:N2}.");
                }
            }

            foreach (var item in items)
            {
                if (string.IsNullOrWhiteSpace(item.Name))
                {
                    throw new ArgumentException("Procurement Import Failed: Hardware descriptor name cannot be blank.");
                }

                newAssets.Add(new Asset
                {
                    Name = item.Name.Trim(),
                    CategoryTag = string.IsNullOrWhiteSpace(item.CategoryTag) ? "General" : item.CategoryTag.Trim(),
                    ProcurementCost = item.ProcurementCost,
                    RoomId = item.RoomId,
                    CustodianId = item.CustodianId,
                    ImageUrl = item.ImageUrl,
                    LifecycleState = LifecycleState.Procured,
                    CreatedAt = timestamp,
                    UpdatedAt = timestamp,
                    IsTemporary = true,
                    ExpiresAt = expirationTimestamp
                });
            }

            await _context.Assets.AddRangeAsync(newAssets, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            return newAssets.Count;
        }

        // Append this implementation method inside AssetService.cs:
        public async Task<bool> ActivateAssetAsync(int assetId, int adminUserId, CancellationToken cancellationToken = default)
        {
            var strategy = _context.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
                try
                {
                    var asset = await _context.Assets.FirstOrDefaultAsync(a => a.Id == assetId, cancellationToken);
                    if (asset == null) throw new KeyNotFoundException($"Asset #{assetId} missing from database context.");
                    if (asset.LifecycleState != LifecycleState.Procured)
                    {
                        throw new InvalidOperationException($"Activation Rejected: Asset #{assetId} is in state '{asset.LifecycleState}' and cannot be promoted from Procured status.");
                    }

                    var timestamp = DateTime.UtcNow;
                    asset.LifecycleState = LifecycleState.Active;
                    asset.UpdatedAt = timestamp;

                    var auditLog = new AuditLog
                    {
                        AssetId = asset.Id,
                        OldRoomId = asset.RoomId,
                        NewRoomId = asset.RoomId,
                        OldCustodianId = asset.CustodianId,
                        NewCustodianId = asset.CustodianId,
                        ModifiedByUserId = adminUserId,
                        Timestamp = timestamp,
                        ChangeSummary = "Status: Procured → Active"
                    };

                    await _context.AuditLogs.AddAsync(auditLog, cancellationToken);
                    await _context.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    return true;
                }
                catch (Exception)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    throw;
                }
            });
        }

        // Append these method implementations inside CentraLog.Infrastructure.Services.AssetService class:

        public async Task<List<string>> GetHardwareNameSuggestionsAsync(string? query, CancellationToken cancellationToken = default)
        {
            var assetQuery = _context.Assets.AsNoTracking();

            if (!string.IsNullOrWhiteSpace(query))
            {
                assetQuery = assetQuery.Where(a => a.Name.Contains(query));
            }

            return await assetQuery
                .Select(a => a.Name)
                .Distinct()
                .OrderBy(name => name)
                .Take(15)
                .ToListAsync(cancellationToken);
        }

        public async Task<List<string>> GetCategoryTagSuggestionsAsync(CancellationToken cancellationToken = default)
        {
            var defaultCommonCategories = new List<string>
            {
                "Workstations",
                "Infrastructure",
                "Peripherals",
                "ICT Equipment",
                "Office Equipment",
                "Laboratory Hardware"
            };

            var databaseCategories = await _context.Assets
                .AsNoTracking()
                .Select(a => a.CategoryTag)
                .Where(c => !string.IsNullOrEmpty(c))
                .Distinct()
                .ToListAsync(cancellationToken);

            return defaultCommonCategories
                .Union(databaseCategories, StringComparer.OrdinalIgnoreCase)
                .OrderBy(c => c)
                .ToList();
        }
    }
}
