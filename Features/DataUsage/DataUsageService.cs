using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Networking.Connectivity;
using ResourceAnalyzer.Models;

namespace ResourceAnalyzer.Services
{
    public interface IDataUsageService
    {
        Task<(List<AppDataUsageItem> Apps, long TotalReceived, long TotalSent)> GetDataUsageAsync(
            string timeRange,
            bool currentNetworkOnly,
            string searchTerm);

        Task<(long TotalReceived, long TotalSent)> GetTodayTotalUsageAsync();
    }

    public class DataUsageService : IDataUsageService
    {
        public async Task<(long TotalReceived, long TotalSent)> GetTodayTotalUsageAsync()
        {
            return await Task.Run(async () =>
            {
                var now = DateTimeOffset.Now;
                var startOfDay = new DateTimeOffset(DateTime.Today);
                if (startOfDay >= now)
                {
                    startOfDay = now.AddSeconds(-1);
                }

                var states = new NetworkUsageStates
                {
                    Roaming = TriStates.DoNotCare,
                    Shared = TriStates.DoNotCare
                };

                long totalReceived = 0;
                long totalSent = 0;

                try
                {
                    var profiles = NetworkInformation.GetConnectionProfiles()?.ToList();
                    if (profiles != null && profiles.Count > 0)
                    {
                        var profileTasks = profiles.Select(async prof =>
                        {
                            long r = 0, s = 0;
                            try
                            {
                                var usageList = await prof.GetNetworkUsageAsync(startOfDay, now, DataUsageGranularity.Total, states).AsTask().ConfigureAwait(false);
                                if (usageList != null)
                                {
                                    foreach (var u in usageList)
                                    {
                                        r += (long)u.BytesReceived;
                                        s += (long)u.BytesSent;
                                    }
                                }
                            }
                            catch { }
                            return (r, s);
                        });

                        var results = await Task.WhenAll(profileTasks).ConfigureAwait(false);
                        foreach (var (r, s) in results)
                        {
                            totalReceived += r;
                            totalSent += s;
                        }
                    }
                }
                catch { }

                // Fallback to GetDataUsageAsync if GetNetworkUsageAsync returned 0 or had issues
                if (totalReceived == 0 && totalSent == 0)
                {
                    try
                    {
                        var (_, r, s) = await GetDataUsageAsync("Today", false, string.Empty);
                        return (r, s);
                    }
                    catch { }
                }

                return (totalReceived, totalSent);
            });
        }

        public async Task<(List<AppDataUsageItem> Apps, long TotalReceived, long TotalSent)> GetDataUsageAsync(
            string timeRange,
            bool currentNetworkOnly,
            string searchTerm)
        {
            return await Task.Run(async () =>
            {
                var now = DateTimeOffset.Now;
                var startOfDay = new DateTimeOffset(DateTime.Today);
                if (startOfDay >= now)
                {
                    startOfDay = now.AddSeconds(-1);
                }

                DateTimeOffset startTime = timeRange switch
                {
                    "Today" => startOfDay,
                    "Last 24 Hours" => now.AddHours(-24),
                    "Last Week" => now.AddDays(-7),
                    "Last Month" => now.AddDays(-30),
                    _ => now.AddYears(-1) // "Full"
                };

                var states = new NetworkUsageStates
                {
                    Roaming = TriStates.DoNotCare,
                    Shared = TriStates.DoNotCare
                };
                var profilesToQuery = new List<ConnectionProfile>();

                try
                {
                    if (currentNetworkOnly)
                    {
                        var primary = NetworkInformation.GetInternetConnectionProfile();
                        if (primary != null)
                        {
                            profilesToQuery.Add(primary);
                        }
                        else
                        {
                            // Fallback: If no profile has direct internet routing, check for active local/constrained profiles
                            var all = NetworkInformation.GetConnectionProfiles();
                            if (all != null)
                            {
                                var active = all.FirstOrDefault(p => p.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None)
                                             ?? all.FirstOrDefault();
                                if (active != null)
                                {
                                    profilesToQuery.Add(active);
                                }
                            }
                        }
                    }
                    else
                    {
                        var all = NetworkInformation.GetConnectionProfiles();
                        if (all != null)
                        {
                            profilesToQuery.AddRange(all);
                        }
                    }
                }
                catch { }

                var appMap = new Dictionary<string, (long In, long Out, string Raw)>(StringComparer.OrdinalIgnoreCase);
                long grandTotalReceived = 0;
                long grandTotalSent = 0;

                if (profilesToQuery.Count > 0)
                {
                    var profileTasks = profilesToQuery.Select(async prof =>
                    {
                        var entries = new List<(string CleanName, long BytesIn, long BytesOut, string AttributionId)>();
                        try
                        {
                            var usageList = await prof.GetAttributedNetworkUsageAsync(startTime, now, states).AsTask().ConfigureAwait(false);
                            if (usageList != null)
                            {
                                foreach (var u in usageList)
                                {
                                    long bytesIn = (long)u.BytesReceived;
                                    long bytesOut = (long)u.BytesSent;
                                    if (bytesIn == 0 && bytesOut == 0) continue;

                                    string cleanName = !string.IsNullOrWhiteSpace(u.AttributionName)
                                        ? u.AttributionName.Trim()
                                        : AppDataUsageItem.CleanAppName(u.AttributionId);

                                    entries.Add((cleanName, bytesIn, bytesOut, u.AttributionId));
                                }
                            }
                        }
                        catch { }
                        return entries;
                    });

                    var profileResults = await Task.WhenAll(profileTasks).ConfigureAwait(false);
                    foreach (var entries in profileResults)
                    {
                        foreach (var entry in entries)
                        {
                            if (appMap.TryGetValue(entry.CleanName, out var existing))
                            {
                                appMap[entry.CleanName] = (existing.In + entry.BytesIn, existing.Out + entry.BytesOut, existing.Raw);
                            }
                            else
                            {
                                appMap[entry.CleanName] = (entry.BytesIn, entry.BytesOut, entry.AttributionId);
                            }

                            grandTotalReceived += entry.BytesIn;
                            grandTotalSent += entry.BytesOut;
                        }
                    }
                }

                long grandTotal = grandTotalReceived + grandTotalSent;
                var list = appMap.AsParallel().Select(kvp =>
                {
                    long total = kvp.Value.In + kvp.Value.Out;
                    double pct = grandTotal > 0 ? (double)total * 100.0 / grandTotal : 0;
                    string desc = ProcessService.GetProcessDescription(0, kvp.Key, kvp.Value.Raw);
                    return new AppDataUsageItem
                    {
                        AppName = kvp.Key,
                        Description = desc,
                        RawIdentifier = kvp.Value.Raw,
                        BytesReceived = kvp.Value.In,
                        BytesSent = kvp.Value.Out,
                        UsagePercent = pct
                    };
                }).ToList();

                // Search filtering
                if (!string.IsNullOrWhiteSpace(searchTerm))
                {
                    string term = searchTerm.Trim();
                    list = list.Where(a =>
                        a.AppName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                        (!string.IsNullOrWhiteSpace(a.Description) && a.Description.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                        a.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
                }

                // Sort by TotalBytes descending
                list = list.OrderByDescending(a => a.TotalBytes).ToList();

                return (list, grandTotalReceived, grandTotalSent);
            });
        }
    }
}
