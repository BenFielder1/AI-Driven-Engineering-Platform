using System.Text;
using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Domain.Stack;

public static partial class StackProfile
{
    // ---------------------------------------------------------------- the agent's reply

    /// <summary>
    /// FR-180: the Stack Analyst's reply checked: one profile block, valid against <paramref name="context"/> (catalog options
    /// only, cited files present at the base commit). Failures are <c>STACK_PROFILE_INVALID</c> with every reason as details,
    /// so the corrective re-run gets them (<see cref="CorrectiveFeedback"/>), and a second failure fails the run.
    /// FR-645: only the Stack Advisor recommends, so a <c>recommendation</c> in the analyst's reply is dropped.
    /// </summary>
    public static Result<ParsedStackProfile> CheckReply(string reply, StackProfileContext context)
    {
        ArgumentNullException.ThrowIfNull(reply);
        ArgumentNullException.ThrowIfNull(context);
        var parsed = Parse(reply);
        if (parsed.IsFailure && Agents.AgentOutput.UnwrapFence(reply) is var unwrapped && unwrapped != reply.Trim() && Parse(unwrapped) is { IsSuccess: true } inner)
        {
            // A reply wrapped whole in a ```markdown fence (FR-27 tolerance).
            parsed = inner;
        }

        if (parsed.IsFailure)
        {
            return Result.Failure<ParsedStackProfile>(new DomainError(ErrorCodes.StackProfileInvalid, "The stack profile couldn't be read: " + string.Join("; ", parsed.Error!.Details))
            {
                Details = parsed.Error.Details,
            });
        }

        var errors = Validate(parsed.Value.Document, context);
        return errors.Count == 0
            ? Result.Success(parsed.Value with { Document = parsed.Value.Document with { Recommendation = null } })
            : Result.Failure<ParsedStackProfile>(new DomainError(ErrorCodes.StackProfileInvalid, $"The stack profile is invalid: {string.Join("; ", errors)}")
            {
                Details = [.. errors.Select(e => e.ToString())],
            });
    }

    /// <summary>FR-180: the corrective re-run's feedback: every reason, and the options each layer may name.</summary>
    public static string CorrectiveFeedback(DomainError error, StackCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(catalog);
        var sb = new StringBuilder("Your previous stack profile was rejected:\n");
        foreach (var detail in error.Details.Count > 0 ? error.Details : [error.Message])
        {
            sb.Append("- ").Append(detail).Append('\n');
        }

        sb.Append("\nName only these catalog options (and only in the layer they belong to):\n");
        foreach (var choice in StackChoices.Order)
        {
            sb.Append("- ").Append(choice).Append(": ")
                .Append(string.Join(", ", catalog.Choice(choice).Options.Where(o => o.Id != StackIds.None).Select(o => o.Id)))
                .Append('\n');
        }

        sb.Append("\nWhen the repository uses something that isn't one of these options, mark the layer \"unsupported\" with option null and ")
            .Append("name it in \"technology\". When you can't tell, mark it \"unknown\" with a question. Cite only files that exist in the repository. ")
            .Append($"Return the complete profile again, with exactly one ```{FenceTag} block.");
        return sb.ToString();
    }

    // ---------------------------------------------------------------- detector

    /// <summary>
    /// §4.27 "Agent versus detector", FR-184: the profile after the deterministic rules. The VCS layer is fixed to the
    /// repository's host; a frontend, backend or data layer the agent decided (an option, or <c>none</c>) that differs from the
    /// detector's single match becomes <c>conflict</c> with both as candidates, whatever the agent's confidence; host choices the
    /// detector found are preselected where the agent left them empty, and listed in <c>detected</c>; the base commit is set.
    /// </summary>
    public static StackProfileDocument Reconcile(StackProfileDocument document, StackDetection? detection, string? repoVcs, string? baseCommitSha)
    {
        ArgumentNullException.ThrowIfNull(document);
        var layers = document.Layers with
        {
            Vcs = new StackProfileLayer
            {
                Option = repoVcs ?? document.Layers.Vcs.Option ?? StackPinning.GitHubVcs,
                Status = StackProfileLayerStatus.Fixed,
                Confidence = StackProfileConfidence.High,
                Evidence = document.Layers.Vcs.Evidence,
            },
        };
        var questions = document.Questions.ToList();
        var hosts = document.Hosts;
        if (detection is not null)
        {
            foreach (var layer in new[] { StackLayers.Frontend, StackLayers.Backend, StackLayers.Data })
            {
                var agent = layers.Get(layer);
                if (detection.Suggestion(layer) is not { } match
                    || agent.Status is not (StackProfileLayerStatus.Inferred or StackProfileLayerStatus.None))
                {
                    continue;
                }

                var agentOption = agent.Status == StackProfileLayerStatus.None ? StackIds.None : agent.Option!;
                if (agentOption == match.Option)
                {
                    continue;
                }

                layers = layers.With(layer, new StackProfileLayer
                {
                    Status = StackProfileLayerStatus.Conflict,
                    Confidence = agent.Confidence,
                    Evidence = agent.Evidence,
                    Candidates =
                    [
                        new StackProfileCandidate(agentOption, agent.Path, AgentSource, agent.Evidence),
                        new StackProfileCandidate(match.Option, match.Path, DetectorSource, EvidenceOf(match.Evidence)),
                    ],
                });
                if (!questions.Any(q => q.Layer == layer))
                {
                    questions.Add(new StackProfileQuestion(layer, $"The analysis found `{agentOption}` but the manifests point to `{match.Option}`. Which does the {layer} use?"));
                }
            }

            var detected = hosts.Detected.ToList();
            string? Host(string choice, string? current)
            {
                if (detection.Suggestion(choice) is not { } found || found.Option == StackIds.None)
                {
                    return current;
                }

                if (current is null || current == found.Option)
                {
                    if (!detected.Contains(choice))
                    {
                        detected.Add(choice);
                    }

                    return found.Option;
                }

                return current;
            }

            hosts = hosts with
            {
                FrontendHost = Host(StackChoices.FrontendHost, hosts.FrontendHost),
                BackendHost = Host(StackChoices.BackendHost, hosts.BackendHost),
                DatabaseHost = Host(StackChoices.DatabaseHost, hosts.DatabaseHost),
            };
            hosts = hosts with { Detected = [.. HostChoices.Where(detected.Contains)] };
        }

        return document with
        {
            SchemaVersion = SchemaVersion,
            BaseCommitSha = baseCommitSha ?? document.BaseCommitSha,
            Layers = layers,
            Hosts = hosts,
            Questions = questions,
        };
    }

    /// <summary>
    /// FR-180 "Fill in manually": a profile from the detector alone: its single matches as <c>inferred</c> (medium confidence),
    /// its conflicting matches as <c>conflict</c>, every other layer <c>unknown</c> with a question; the VCS fixed to the
    /// repository's host; detected hosts preselected. No agent findings.
    /// </summary>
    public static StackProfileDocument FromDetection(StackDetection? detection, string? repoVcs, string? baseCommitSha)
    {
        var layers = new StackProfileLayers(StackProfileLayer.Unknown, StackProfileLayer.Unknown, StackProfileLayer.Unknown, StackProfileLayer.Unknown);
        var questions = new List<StackProfileQuestion>();
        foreach (var layer in new[] { StackLayers.Frontend, StackLayers.Backend, StackLayers.Data })
        {
            StackProfileLayer value;
            if (detection?.Suggestion(layer) is { } match)
            {
                value = match.Option == StackIds.None
                    ? new StackProfileLayer { Status = StackProfileLayerStatus.None, Confidence = StackProfileConfidence.Medium }
                    : new StackProfileLayer
                    {
                        Option = match.Option,
                        Path = layer is StackLayers.Frontend or StackLayers.Backend ? match.Path : null,
                        Mode = layer == StackLayers.Data ? match.Mode : null,
                        Status = StackProfileLayerStatus.Inferred,
                        Confidence = StackProfileConfidence.Medium,
                        Evidence = EvidenceOf(match.Evidence),
                    };
            }
            else if (detection?.Conflict(layer) is { } conflict)
            {
                value = new StackProfileLayer
                {
                    Status = StackProfileLayerStatus.Conflict,
                    Candidates = [.. conflict.Candidates.Select(c => new StackProfileCandidate(c.Option, c.Path, DetectorSource, EvidenceOf(c.Evidence)))],
                };
                questions.Add(new StackProfileQuestion(layer, $"The manifests point to {string.Join(" and ", conflict.Candidates.Select(c => $"`{c.Option}`"))}. Which does the {layer} use?"));
            }
            else
            {
                value = StackProfileLayer.Unknown;
                questions.Add(new StackProfileQuestion(layer, $"What does the repository use for the {layer}?"));
            }

            layers = layers.With(layer, value);
        }

        var document = new StackProfileDocument { BaseCommitSha = baseCommitSha, Layers = layers, Questions = questions };
        return Reconcile(document, detection is null ? null : new StackDetection([.. detection.Suggestions.Where(s => HostChoices.Contains(s.Choice))], []), repoVcs, baseCommitSha);
    }

    /// <summary>The detector's evidence strings as cited files: the last <c>`path`</c> in each (e.g. "`vue` 3.5 in `frontend/package.json`").</summary>
    public static IReadOnlyList<StackProfileEvidence> EvidenceOf(IEnumerable<string> evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        var result = new List<StackProfileEvidence>();
        foreach (var text in evidence)
        {
            var ticks = text.Split('`');
            var file = ticks.Length >= 3
                ? ticks.Where((_, i) => i % 2 == 1).LastOrDefault(t => t.Contains('/', StringComparison.Ordinal) || t.Contains('.', StringComparison.Ordinal))
                : null;
            if (file is not null && result.Count < MaxEvidence)
            {
                result.Add(new StackProfileEvidence(file.TrimEnd('/') is { Length: > 0 } trimmed ? trimmed : file, text));
            }
        }

        return result;
    }

    // ---------------------------------------------------------------- approval

    /// <summary>
    /// FR-183's selection: what <c>PUT /stack</c> would validate for the profile. Every layer explicit (None as
    /// <c>none</c>); the local dev loop is left to its default (R12) when the profile doesn't set it.
    /// </summary>
    public static StackSelection ToSelection(StackProfileDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var l = document.Layers;
        var h = document.Hosts;
        return new StackSelection
        {
            Frontend = new StackComponentPick(l.Frontend.Option ?? StackIds.None, l.Frontend.Option is null ? null : l.Frontend.Path),
            Backend = new StackComponentPick(l.Backend.Option ?? StackIds.None, l.Backend.Option is null ? null : l.Backend.Path),
            Data = new StackDataPick(l.Data.Option ?? StackIds.None, l.Data.Option is null ? null : l.Data.Mode),
            Vcs = l.Vcs.Option is { } vcs ? new StackVcsPick(vcs) : null,
            Deploy = new StackDeployPick(h.FrontendHost ?? StackIds.None, h.BackendHost ?? StackIds.None, h.DatabaseHost ?? StackIds.None, h.Local)
            {
                SeparateParts = h.SeparateParts.Count == 0 ? null : h.SeparateParts,
            },
            OriginModel = h.OriginModel,
        };
    }

    /// <summary>
    /// FR-181, FR-183, §4.27 "Approval": <c>STACK_PROFILE_INCOMPLETE</c> (details: the unresolved layers) unless every layer's
    /// status allows approval; with <c>generalist</c>, approval with no composition; otherwise the composition from
    /// <see cref="StackCompatibility.Validate"/> after R5 (<paramref name="repoHost"/>), or <c>VCS_MISMATCH</c>,
    /// <c>VALIDATION</c> or <c>STACK_INCOMPATIBLE</c> (with the violations).
    /// </summary>
    public static Result<StackProfileApproval> Approve(StackProfileDocument document, StackCatalog catalog, StackVcsPick? repoHost)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(catalog);
        var unresolved = Unresolved(document);
        if (unresolved.Count > 0)
        {
            return Result.Failure<StackProfileApproval>(new DomainError(
                ErrorCodes.StackProfileIncomplete,
                $"Answer these before approving: {string.Join(", ", unresolved)}.")
            {
                Details = unresolved,
            });
        }

        if (document.Generalist)
        {
            return Result.Success(new StackProfileApproval(null, Generalist: true));
        }

        var fixedVcs = StackPinning.FixVcs(ToSelection(document), repoHost);
        if (fixedVcs.IsFailure)
        {
            return Result.Failure<StackProfileApproval>(fixedVcs.Error!);
        }

        var validation = StackCompatibility.Validate(fixedVcs.Value, catalog);
        if (validation.InputErrors.Count > 0)
        {
            return Result.Failure<StackProfileApproval>(new DomainError(ErrorCodes.Validation, "The stack choices are invalid.")
            {
                Details = [.. validation.InputErrors.Select(e => e.ToString())],
            });
        }

        return validation.Composition is { } composition
            ? Result.Success(new StackProfileApproval(composition, Generalist: false))
            : Result.Failure<StackProfileApproval>(StackCompatibility.IncompatibleError(validation.Violations));
    }
}
