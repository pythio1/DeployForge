using DeployForge.Domain.Entities;
using DeployForge.Application.PipelineRuns;

namespace DeployForge.Infrastructure.Execution;

internal static class DockerExecutionScriptBuilder
{
    public static string BuildCloneScript(
        string repositoryUrl,
        bool hasSecret)
    {
        var quotedRepositoryUrl = Quote(repositoryUrl);
        var authentication = hasSecret
            ? "cat > /tmp/deployforge-askpass <<'EOF'\n" +
              "#!/bin/sh\n" +
              "case \"$1\" in\n" +
              "  *Username*) printf '%s\\n' 'x-access-token' ;;\n" +
              "  *Password*) printf '%s\\n' \"$DEPLOYFORGE_REPOSITORY_SECRET\" ;;\n" +
              "esac\n" +
              "EOF\n" +
              "chmod 700 /tmp/deployforge-askpass\n" +
              "export GIT_ASKPASS=/tmp/deployforge-askpass\n"
            : string.Empty;

        return "set -eu\n" +
               "command -v git >/dev/null 2>&1 || " +
               "{ echo 'Git is not installed in the executor image.' >&2; exit 127; }\n" +
               authentication +
               $"git clone --depth 1 -- {quotedRepositoryUrl} /workspace\n" +
               "rm -f /tmp/deployforge-askpass\n";
    }

    public static string BuildExecutionScript(
        IReadOnlyList<PipelineStep> steps)
    {
        var commands = steps.OrderBy(step => step.Order).Select(step =>
            $"printf '\\036DEPLOYFORGE_STEP_START:{step.Id}\\n'\n" +
            "set +e\n" +
            $"/bin/sh -c {Quote(step.Command)}\n" +
            "deployforge_exit=$?\n" +
            "set -e\n" +
            $"printf '\\n\\036DEPLOYFORGE_STEP_END:{step.Id}:%s\\n' \"$deployforge_exit\"\n" +
            "if [ \"$deployforge_exit\" -ne 0 ]; then exit \"$deployforge_exit\"; fi");

        return "set -eu\ncd /workspace\n" + string.Join("\n", commands);
    }

    public static ParsedExecutionOutput ParseExecutionOutput(
        string output,
        IReadOnlyList<PipelineStep> steps,
        long overallExitCode)
    {
        var results = new List<PipelineStepExecutionResult>();
        var cleanLines = new List<string>();
        var now = DateTimeOffset.UtcNow;
        var started = new HashSet<Guid>();

        foreach (var line in output.Replace("\r\n", "\n").Split('\n'))
        {
            var marker = line.TrimStart('\u001e');

            if (marker.StartsWith("DEPLOYFORGE_STEP_START:", StringComparison.Ordinal) &&
                Guid.TryParse(marker["DEPLOYFORGE_STEP_START:".Length..], out var startId))
            {
                started.Add(startId);
                continue;
            }

            if (marker.StartsWith("DEPLOYFORGE_STEP_END:", StringComparison.Ordinal))
            {
                var parts = marker.Split(':');

                if (parts.Length == 3 && Guid.TryParse(parts[1], out var stepId) &&
                    int.TryParse(parts[2], out var exitCode))
                {
                    results.Add(new PipelineStepExecutionResult(
                        stepId,
                        exitCode,
                        now,
                        now));
                    continue;
                }
            }

            cleanLines.Add(line);
        }

        if (overallExitCode != 0)
        {
            var completed = results.Select(result => result.PipelineStepId).ToHashSet();
            var interrupted = steps.OrderBy(step => step.Order)
                .FirstOrDefault(step => started.Contains(step.Id) && !completed.Contains(step.Id));

            if (interrupted is not null)
            {
                results.Add(new PipelineStepExecutionResult(
                    interrupted.Id,
                    (int)overallExitCode,
                    now,
                    now));
            }
        }

        return new ParsedExecutionOutput(
            string.Join('\n', cleanLines).TrimEnd(),
            results.OrderBy(result =>
                    steps.First(step => step.Id == result.PipelineStepId).Order)
                .ToArray());
    }

    private static string Quote(string value)
    {
        return "'" + value.Replace("'", "'\"'\"'") + "'";
    }
}

internal sealed record ParsedExecutionOutput(
    string StandardOutput,
    IReadOnlyList<PipelineStepExecutionResult> Steps);
