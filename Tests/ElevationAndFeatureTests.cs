using System;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;
using ResourceAnalyzer.Helpers;
using ResourceAnalyzer.Models;
using ResourceAnalyzer.Services;

namespace ResourceAnalyzer.Tests
{
    public class ElevationAndFeatureTests
    {
        private readonly ITestOutputHelper _output;

        public ElevationAndFeatureTests(ITestOutputHelper output)
        {
            _output = output;
        }

        [Fact]
        public void NativeTrayIcon_EnsureHiddenInNotificationArea_DoesNotThrow()
        {
            NativeTrayIcon.EnsureHiddenInNotificationArea();
        }

        [Fact]
        public void NativeMethods_CreateCrossIntegrityEvent_CreatesAndSignalsEvent()
        {
            string evtName = "ResourceAnalyzer_TestCrossEvent_" + Guid.NewGuid().ToString("N");
            using var evt = NativeMethods.CreateCrossIntegrityEvent(evtName, false, false);
            Assert.NotNull(evt);
            bool signaled = evt.Set();
            Assert.True(signaled);
        }

        [Fact]
        public void UpdateService_GetCurrentVersion_ReturnsValidVersion()
        {
            var service = new UpdateService();
            string version = service.GetCurrentVersion();
            _output.WriteLine($"Current Version: {version}");
            Assert.False(string.IsNullOrWhiteSpace(version));
            Assert.True(Version.TryParse(version, out _));
        }

        [Fact]
        public async Task UpdateService_CheckForUpdatesAsync_ConnectsToGitHub()
        {
            var service = new UpdateService();
            var info = await service.CheckForUpdatesAsync();

            _output.WriteLine($"GitHub Check Success: {info.IsSuccess}");
            _output.WriteLine($"Message: {info.Message}");
            _output.WriteLine($"Latest Version: {info.LatestVersion}");
            _output.WriteLine($"Has Update: {info.HasUpdate}");

            Assert.NotNull(info);
            Assert.False(string.IsNullOrWhiteSpace(info.LatestVersion));
            Assert.False(string.IsNullOrWhiteSpace(info.Message));
        }

        [Fact]
        public void ProcessItem_HasCpuPercent_BehavesCorrectly()
        {
            var proc = new ProcessItem { Pid = 1234, Name = "TestApp" };
            proc.CpuPercent = 0.2;
            Assert.False(proc.HasCpuPercent);

            bool propChangedFired = false;
            proc.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(ProcessItem.HasCpuPercent)) propChangedFired = true;
            };

            proc.CpuPercent = 1.5;
            Assert.True(proc.HasCpuPercent);
            Assert.True(propChangedFired);
        }

        [Fact]
        public void AppDataUsageItem_UsagePercent_BehavesCorrectly()
        {
            var item = new AppDataUsageItem { AppName = "Browser" };
            item.UsagePercent = 0.3;
            Assert.False(item.HasPercent);

            bool propChangedFired = false;
            item.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(AppDataUsageItem.HasPercent)) propChangedFired = true;
            };

            item.UsagePercent = 25.0;
            Assert.True(item.HasPercent);
            Assert.True(propChangedFired);
        }

        [Fact]
        public void InitializeProcessSecurity_DoesNotThrow()
        {
            // Verifies that DLL preloading protection runs safely without exception
            NativeMethods.InitializeProcessSecurity();
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("notepad.txt")]
        [InlineData("calc.bat")]
        [InlineData("C:\\nonexistent\\setup.exe")]
        public void LaunchInstaller_InvalidOrNonExePath_ReturnsFalse(string path)
        {
            var service = new UpdateService();
            bool result = service.LaunchInstaller(path);
            Assert.False(result);
        }

        [Theory]
        [InlineData("http://example.com/test.exe")]
        [InlineData("ftp://example.com/test.exe")]
        [InlineData("file:///C:/test.exe")]
        [InlineData("javascript:alert(1)")]
        [InlineData("https://evil.example.com/setup.exe")]
        [InlineData("https://notgithub.com/setup.exe")]
        public async Task DownloadInstallerAsync_NonHttpsOrUntrustedHost_ReturnsNull(string url)
        {
            var service = new UpdateService();
            string? result = await service.DownloadInstallerAsync(url);
            Assert.Null(result);
        }

        [Fact]
        public void IsTrustedDownloadUri_AllowsOnlyGitHubHttpsHosts()
        {
            Assert.True(UpdateService.IsTrustedDownloadUri(new Uri("https://github.com/AccessibleTools/Resource-Analyzer-for-Windows/releases/download/v2.0.5/ResourceAnalyzer_Setup_v2.0.5.exe")));
            Assert.True(UpdateService.IsTrustedDownloadUri(new Uri("https://objects.githubusercontent.com/test.exe")));
            Assert.False(UpdateService.IsTrustedDownloadUri(new Uri("https://evil.com/test.exe")));
            Assert.False(UpdateService.IsTrustedDownloadUri(new Uri("http://github.com/test.exe")));
        }

        [Fact]
        public void ShouldPerformDailyCheck_DisabledInSettings_ReturnsFalse()
        {
            var service = new UpdateService();
            var settings = new Models.AppSettings { AutoCheckUpdatesDaily = false };
            Assert.False(service.ShouldPerformDailyCheck(settings));
        }

        [Fact]
        public void ShouldPerformDailyCheck_NeverChecked_ReturnsTrue()
        {
            var service = new UpdateService();
            var settings = new Models.AppSettings { AutoCheckUpdatesDaily = true, LastUpdateCheckUtc = null };
            Assert.True(service.ShouldPerformDailyCheck(settings));
        }

        [Fact]
        public void ShouldPerformDailyCheck_AlreadyCheckedToday_ReturnsFalse()
        {
            var service = new UpdateService();
            var settings = new Models.AppSettings { AutoCheckUpdatesDaily = true };
            service.RecordCheckPerformed(settings);

            Assert.False(service.ShouldPerformDailyCheck(settings));
        }

        [Fact]
        public void ShouldPerformDailyCheck_CheckedYesterday_ReturnsTrue()
        {
            var service = new UpdateService();
            var settings = new Models.AppSettings
            {
                AutoCheckUpdatesDaily = true,
                LastUpdateCheckUtc = DateTime.UtcNow.AddHours(-25).ToString("O")
            };

            Assert.True(service.ShouldPerformDailyCheck(settings));
        }

        [Fact]
        public async Task CollectionHelper_SynchronizeInPlace_WhenSelectedItemRemoved_SelectsAdjacentItem()
        {
            var collection = new System.Collections.ObjectModel.ObservableCollection<string> { "item1", "item2", "item3", "item4" };
            var map = new System.Collections.Generic.Dictionary<string, string>
            {
                ["item1"] = "item1",
                ["item2"] = "item2",
                ["item3"] = "item3",
                ["item4"] = "item4"
            };

            var tcs = new System.Threading.Tasks.TaskCompletionSource<bool>();
            var thread = new System.Threading.Thread(() =>
            {
                try
                {
                    var listBox = new System.Windows.Controls.ListBox();
                    listBox.ItemsSource = collection;
                    listBox.SelectedIndex = 2; // "item3"

                    var incoming = new System.Collections.Generic.List<string> { "item1", "item2", "item4" };
                    CollectionHelper.SynchronizeInPlace(
                        collection,
                        map,
                        incoming,
                        x => x,
                        (existing, inc) => { },
                        listBox);

                    Assert.Equal(2, listBox.SelectedIndex);
                    Assert.Equal("item4", listBox.SelectedItem);
                    tcs.SetResult(true);
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
            });
            thread.SetApartmentState(System.Threading.ApartmentState.STA);
            thread.Start();
            bool result = await tcs.Task;
            Assert.True(result);
        }

        [Fact]
        public void ProcessMatchesLetter_IgnoresRegisteredTrademarkR()
        {
            var item = new ProcessItem
            {
                Pid = 1234,
                Name = "AggregatorHost.exe",
                Description = "Microsoft (R) Aggregator Host"
            };

            // 'R' should NOT match the (R) registered trademark notation!
            Assert.False(MainWindow.ProcessMatchesLetter(item, 'R'));

            // 'M' should match visible first letter "Microsoft"
            Assert.True(MainWindow.ProcessMatchesLetter(item, 'M'));

            // 'A' and 'H' should NOT match since visible name starts with 'M'
            Assert.False(MainWindow.ProcessMatchesLetter(item, 'A'));
            Assert.False(MainWindow.ProcessMatchesLetter(item, 'H'));
        }

        [Fact]
        public void ProcessMatchesLetter_MatchesVisibleDisplayNameFirst()
        {
            var audioItem = new ProcessItem
            {
                Pid = 5678,
                Name = "audiodg.exe",
                Description = "Windows Audio Device Graph Isolation"
            };

            // 'W' matches because description starts with "Windows Audio..."
            Assert.True(MainWindow.ProcessMatchesLetter(audioItem, 'W'));

            // 'A' should NOT match because visible display starts with 'W', not 'A'
            Assert.False(MainWindow.ProcessMatchesLetter(audioItem, 'A'));

            // Process without description matches its executable name
            var cmdItem = new ProcessItem
            {
                Pid = 9999,
                Name = "cmd.exe",
                Description = ""
            };
            Assert.True(MainWindow.ProcessMatchesLetter(cmdItem, 'C'));

            // Group child with sub-process detail matches sub-process detail
            var childItem = new ProcessItem
            {
                Pid = 1111,
                Name = "svchost.exe",
                Description = "Host Process for Windows Services",
                IsGroupChild = true,
                SubProcessDetail = "AudioEndpointBuilder"
            };
            Assert.True(MainWindow.ProcessMatchesLetter(childItem, 'A'));
            Assert.False(MainWindow.ProcessMatchesLetter(childItem, 'H'));
        }

        [Fact]
        public void NativeTrayIcon_Tooltip_ContainsSpeedAndFitsWin32Limit()
        {
            string tooltip = NativeTrayIcon.TrayTooltipText;
            Assert.Contains("Network Speed", tooltip);
            Assert.True(tooltip.Length < 128, "Tray tooltip length must be under the 128 character NOTIFYICONDATA szTip limit");
        }
    }
}
