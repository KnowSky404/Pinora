using System.Globalization;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class RecentCalendarTests
{
    [Fact]
    public Task ReopeningUnderAnotherCalendarKeepsLocalTimeAndSearchResults() => StaThread.Run(() =>
    {
        const string timestamp = "2100-03-07 17:08:09";
        var local = new DateTime(2100, 3, 7, 17, 8, 9, DateTimeKind.Local);
        var target = new RecentImage(new Whiteboard(32, 24, false).Create(), local) { Name = "sample", Starred = true };
        RecentImage[] entries = [
            new(new Whiteboard(24, 32, false).Create(), local.AddSeconds(1)),
            target,
            new(new Whiteboard(24, 24, false).Create(), local.AddDays(-1))
        ];
        var history = new RecentImages();
        history.Configure(true, 10);
        history.Restore(entries);
        long revision = history.Revision;

        void Open(string locale, Calendar calendar)
        {
            var culture = new CultureInfo(locale, useUserOverride: false);
            culture.DateTimeFormat.Calendar = calendar;
            CultureInfo.CurrentCulture = culture;
            var gallery = new RecentWindow(history);
            try
            {
                gallery.Show();
                Assert.Equal(timestamp, target.Timestamp);
                gallery.Query.Text = timestamp;
                Assert.Same(target, Assert.Single(gallery.List.Items.Cast<RecentImage>()));
                Assert.Same(target.Image, gallery.Preview.Source);
                Assert.Contains(timestamp, gallery.Details.Text);
            }
            finally { gallery.Close(); }
            Assert.Equal(entries, history.Entries);
            Assert.Equal(revision, history.Revision);
        }

        var original = CultureInfo.CurrentCulture;
        try
        {
            Open("ar-SA", new UmAlQuraCalendar());
            Open("th-TH", new ThaiBuddhistCalendar());
        }
        finally { CultureInfo.CurrentCulture = original; }
    });
}
