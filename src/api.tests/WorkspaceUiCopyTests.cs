using Xunit;

namespace Intranet.Api.Tests;

public class WorkspaceUiCopyTests
{
    [Fact]
    public void AgenticWorkspaceUiUsesTopicAndPublicCopy()
    {
        var root = FindAgenticWorkspaceDir();
        var files = Directory.GetFiles(root, "*.tsx", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(root, "*.ts", SearchOption.AllDirectories))
            .Where(p => !p.EndsWith($"{Path.DirectorySeparatorChar}api.ts", StringComparison.Ordinal)
                && !p.EndsWith($"{Path.DirectorySeparatorChar}realtime.ts", StringComparison.Ordinal))
            .ToArray();
        var joined = string.Join("\n", files.Select(File.ReadAllText));

        Assert.Contains("New topic", joined, StringComparison.Ordinal);
        Assert.Contains("Rename topic", joined, StringComparison.Ordinal);
        Assert.Contains("Share topic", joined, StringComparison.Ordinal);
        Assert.Contains("Start a new topic for each subject or task", joined, StringComparison.Ordinal);
        Assert.Contains("Lab results review", joined, StringComparison.Ordinal);
        Assert.Contains("<SectionLabel>Public</SectionLabel>", joined, StringComparison.Ordinal);
        Assert.Contains("Browse Public", joined, StringComparison.Ordinal);

        Assert.DoesNotContain("New chat", joined, StringComparison.Ordinal);
        Assert.DoesNotContain("Rename chat", joined, StringComparison.Ordinal);
        Assert.DoesNotContain("Share chat", joined, StringComparison.Ordinal);
        Assert.DoesNotContain("My chats", joined, StringComparison.Ordinal);
        Assert.DoesNotContain("Unscoped chats", joined, StringComparison.Ordinal);
        Assert.DoesNotContain("<SectionLabel>Repository</SectionLabel>", joined, StringComparison.Ordinal);
        Assert.DoesNotContain("Chat in this folder", joined, StringComparison.Ordinal);
        Assert.DoesNotContain("Chats in this project", joined, StringComparison.Ordinal);

        var app = File.ReadAllText(Path.Combine(root, "..", "App.tsx"));
        Assert.Contains("Public files", app, StringComparison.Ordinal);
        Assert.DoesNotContain("common repository", app, StringComparison.Ordinal);
    }

    private static string FindAgenticWorkspaceDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "web", "src", "agentic-workspace");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not find src/web/src/agentic-workspace.");
    }
}
