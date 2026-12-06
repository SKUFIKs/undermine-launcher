using System;
using System.IO;
using UnderMine.Services;
using Xunit;

namespace UnderMine.Tests;

public class CrashReporterTests
{
    [Fact]
    public void CreateReport_WritesDetailsToDisk()
    {
        var directory = Path.Combine(
            Path.GetTempPath(), "undermine-crash-tests", Guid.NewGuid().ToString("N"));
        var previous = CrashReporter.LogDirectory;

        try
        {
            CrashReporter.Initialize(directory);

            var report = CrashReporter.CreateReport(
                new InvalidOperationException("boom"), "test context");

            Assert.Equal("InvalidOperationException: boom", report.Summary);
            Assert.True(File.Exists(report.ReportPath));

            var text = File.ReadAllText(report.ReportPath);
            Assert.Contains("boom", text);
            Assert.Contains("test context", text);
            Assert.Contains("InvalidOperationException", text);
        }
        finally
        {
            CrashReporter.Initialize(previous);

            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Summary_WithoutException_UsesContext()
    {
        var report = new CrashReportInfo("context", null, string.Empty, "details");

        Assert.Equal("context", report.Summary);
    }
}
