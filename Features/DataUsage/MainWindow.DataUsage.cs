using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ResourceAnalyzer.Helpers;
using ResourceAnalyzer.Models;

namespace ResourceAnalyzer
{
    public partial class MainWindow : Window
    {
        #region Data Usage Management

        private List<AppDataUsageItem> _cachedRawDataUsageApps = new();
        private long _cachedRawDataRecv;
        private long _cachedRawDataSent;
        private string _cachedRawDataTimeRange = string.Empty;
        private bool _cachedRawDataCurrentOnly;
        private DateTime _cachedRawDataFetchedAt = DateTime.MinValue;
        private int _dataUsageRequestSeq;

        private (bool CurrentOnly, string TimeRange) GetCurrentDataUsageFilterSettings()
        {
            bool currentOnly = cmbDataNetwork.SelectedIndex != 1; // 0 = Current (Default), 1 = All Networks
            string timeRange = cmbDataTimeRange.SelectedIndex switch
            {
                0 => "Full",
                1 => "Last Month",
                2 => "Last Week",
                3 => "Last 24 Hours",
                4 => "Today",
                _ => "Full"
            };
            return (currentOnly, timeRange);
        }

        private static List<AppDataUsageItem> FilterDataUsageApps(
            IReadOnlyList<AppDataUsageItem> rawApps,
            string search,
            out long totalRecv,
            out long totalSent)
        {
            if (string.IsNullOrWhiteSpace(search))
            {
                totalRecv = 0;
                totalSent = 0;
                var copy = new List<AppDataUsageItem>(rawApps.Count);
                foreach (var a in rawApps)
                {
                    copy.Add(a);
                    totalRecv += a.BytesReceived;
                    totalSent += a.BytesSent;
                }
                return copy;
            }

            string term = search.Trim();
            var filtered = new List<AppDataUsageItem>();
            totalRecv = 0;
            totalSent = 0;
            foreach (var a in rawApps)
            {
                if (a.AppName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(a.Description) && a.Description.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                    a.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase))
                {
                    filtered.Add(a);
                    totalRecv += a.BytesReceived;
                    totalSent += a.BytesSent;
                }
            }
            return filtered;
        }

        private void ApplyDataUsageFilterFromCache(bool inPlaceUpdate)
        {
            string search = txtDataSearch.Text;
            var filtered = FilterDataUsageApps(_cachedRawDataUsageApps, search, out long totalRecv, out long totalSent);
            if (string.IsNullOrWhiteSpace(search))
            {
                totalRecv = _cachedRawDataRecv;
                totalSent = _cachedRawDataSent;
            }

            long grandTotal = totalRecv + totalSent;
            string summary = $"Showing {filtered.Count} applications. Total: {FormatHelper.FormatBytes(grandTotal)} (Down: {FormatHelper.FormatBytes(totalRecv)}, Up: {FormatHelper.FormatBytes(totalSent)}).";
            txtDataSummary.Text = summary;

            if (inPlaceUpdate && _dataUsageItems.Count > 0)
            {
                UpdateDataUsageCollectionInPlace(filtered);
                return;
            }

            _dataUsageItems.Clear();
            _dataUsageMap.Clear();
            foreach (var a in filtered)
            {
                _dataUsageItems.Add(a);
                _dataUsageMap[a.AppName] = a;
            }

            if (_dataUsageItems.Count > 0)
            {
                if (!string.IsNullOrWhiteSpace(search) || lstDataUsage.SelectedIndex < 0)
                {
                    lstDataUsage.SelectedIndex = 0;
                }
            }
        }

        private async Task PrewarmDataUsageListAsync()
        {
            try
            {
                var (currentOnly, timeRange) = await Dispatcher.InvokeAsync(GetCurrentDataUsageFilterSettings);
                var (rawApps, totalRecv, totalSent) = await _dataUsageService.GetDataUsageAsync(timeRange, currentOnly, string.Empty);

                await Dispatcher.InvokeAsync(() =>
                {
                    var (nowCurrentOnly, nowTimeRange) = GetCurrentDataUsageFilterSettings();
                    if (nowCurrentOnly == currentOnly && string.Equals(nowTimeRange, timeRange, StringComparison.Ordinal))
                    {
                        _cachedRawDataUsageApps = rawApps;
                        _cachedRawDataRecv = totalRecv;
                        _cachedRawDataSent = totalSent;
                        _cachedRawDataCurrentOnly = currentOnly;
                        _cachedRawDataTimeRange = timeRange;
                        _cachedRawDataFetchedAt = DateTime.UtcNow;

                        if (_dataUsageItems.Count == 0)
                        {
                            ApplyDataUsageFilterFromCache(inPlaceUpdate: false);
                        }
                    }
                });
            }
            catch { }
        }

        private async Task RefreshDataUsageAsync(bool announce = false, bool useCacheIfFresh = false)
        {
            try
            {
                var (currentOnly, timeRange) = GetCurrentDataUsageFilterSettings();

                bool cacheMatches = _cachedRawDataFetchedAt != DateTime.MinValue &&
                    _cachedRawDataCurrentOnly == currentOnly &&
                    string.Equals(_cachedRawDataTimeRange, timeRange, StringComparison.Ordinal);

                if (useCacheIfFresh && cacheMatches)
                {
                    ApplyDataUsageFilterFromCache(inPlaceUpdate: _dataUsageItems.Count > 0);
                    if ((DateTime.UtcNow - _cachedRawDataFetchedAt).TotalSeconds < 5)
                    {
                        if (announce)
                        {
                            _speechService.Speak(txtDataSummary.Text, interrupt: true);
                            txtAnnouncement.Text = txtDataSummary.Text;
                        }
                        return;
                    }
                }

                int requestSeq = ++_dataUsageRequestSeq;
                var (rawApps, totalRecv, totalSent) = await _dataUsageService.GetDataUsageAsync(timeRange, currentOnly, string.Empty);
                if (requestSeq != _dataUsageRequestSeq) return;

                _cachedRawDataUsageApps = rawApps;
                _cachedRawDataRecv = totalRecv;
                _cachedRawDataSent = totalSent;
                _cachedRawDataCurrentOnly = currentOnly;
                _cachedRawDataTimeRange = timeRange;
                _cachedRawDataFetchedAt = DateTime.UtcNow;

                ApplyDataUsageFilterFromCache(inPlaceUpdate: useCacheIfFresh && _dataUsageItems.Count > 0);

                if (announce)
                {
                    string summary = txtDataSummary.Text;
                    _speechService.Speak(summary, interrupt: true);
                    txtAnnouncement.Text = summary;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error querying data usage: {ex.Message}");
                txtDataSummary.Text = "Unable to load data usage on this connection.";
            }
        }

        private async Task RefreshDataUsageRealtimeAsync()
        {
            try
            {
                var (currentOnly, timeRange) = GetCurrentDataUsageFilterSettings();
                int requestSeq = ++_dataUsageRequestSeq;

                var (rawApps, totalRecv, totalSent) = await _dataUsageService.GetDataUsageAsync(timeRange, currentOnly, string.Empty);
                if (requestSeq != _dataUsageRequestSeq) return;

                _cachedRawDataUsageApps = rawApps;
                _cachedRawDataRecv = totalRecv;
                _cachedRawDataSent = totalSent;
                _cachedRawDataCurrentOnly = currentOnly;
                _cachedRawDataTimeRange = timeRange;
                _cachedRawDataFetchedAt = DateTime.UtcNow;

                ApplyDataUsageFilterFromCache(inPlaceUpdate: true);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error in realtime data usage scan: {ex.Message}");
            }
        }

        private void UpdateDataUsageCollectionInPlace(List<AppDataUsageItem> newItems)
        {
            CollectionHelper.SynchronizeInPlace(
                _dataUsageItems,
                _dataUsageMap,
                newItems,
                a => a.AppName,
                (existing, incoming) =>
                {
                    existing.BytesReceived = incoming.BytesReceived;
                    existing.BytesSent = incoming.BytesSent;
                    existing.UsagePercent = incoming.UsagePercent;
                },
                lstDataUsage,
                isFullReset: false,
                StringComparer.OrdinalIgnoreCase);
        }

        private void CmbDataFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUI) return;
            _ = RefreshDataUsageAsync(announce: false);
            SaveSettingsFromUI(silent: true);
        }

        private void TxtDataSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (tabDataUsage.IsSelected)
            {
                var (currentOnly, timeRange) = GetCurrentDataUsageFilterSettings();
                if (_cachedRawDataFetchedAt != DateTime.MinValue &&
                    _cachedRawDataCurrentOnly == currentOnly &&
                    string.Equals(_cachedRawDataTimeRange, timeRange, StringComparison.Ordinal))
                {
                    ApplyDataUsageFilterFromCache(inPlaceUpdate: false);
                }
                else
                {
                    _ = RefreshDataUsageAsync(announce: false);
                }
            }
        }

        private void TxtDataSearch_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (_dataUsageItems.Count > 0)
                {
                    SelectAndFocusIndex(lstDataUsage, lstDataUsage.SelectedIndex >= 0 ? lstDataUsage.SelectedIndex : 0);
                }
                else
                {
                    lstDataUsage.Focus();
                }
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                txtDataSearch.Text = string.Empty;
                lstDataUsage.Focus();
            }
        }

        private void CtxDataUsageCopyDetails_Click(object sender, RoutedEventArgs e)
        {
            if (lstDataUsage.SelectedItem is AppDataUsageItem dataItem)
            {
                if (SafeClipboard.TrySetText(dataItem.DisplayText))
                {
                    _speechService.Speak($"Copied {dataItem.DisplayName} data usage to clipboard.", interrupt: true);
                    txtAnnouncement.Text = $"Copied {dataItem.DisplayName} data usage to clipboard.";
                }
            }
        }

        private void LstDataUsage_KeyDown(object sender, KeyEventArgs e)
        {
            if (HandleListCtrlHomeEnd(lstDataUsage, e, _dataUsageItems.Count))
            {
                return;
            }

            if (e.Key == Key.F5)
            {
                e.Handled = true;
                _ = RefreshDataUsageAsync(announce: true);
            }
            else if (e.Key == Key.C && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                e.Handled = true;
                CtxDataUsageCopyDetails_Click(sender, e);
            }
        }

        #endregion
    }
}
