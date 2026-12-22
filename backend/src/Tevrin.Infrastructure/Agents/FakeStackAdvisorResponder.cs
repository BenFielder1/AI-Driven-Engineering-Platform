using System.Text.Json;
using Tevrin.Domain.Sdlc;
using Tevrin.Domain.Stack;
using Tevrin.Engine.Runtime.Llm;

namespace Tevrin.Infrastructure.Agents;

/// <summary>
/// FR-642 (D13): the Fake Stack Advisor. By default it recommends Next.js full-stack with Prisma on Vercel and Supabase. The
/// brief picks another answer:
/// <list type="bullet">
/// <item><see cref="AspNetMarker"/>: a React SPA with an ASP.NET Core API on Render;</item>
/// <item><see cref="NothingFitsMarker"/>: nothing in the catalog fits;</item>
/// <item><see cref="InvalidOnceMarker"/>: the first answer names <c>be-django</c>, the corrective one is the default;</item>
/// <item><see cref="InvalidMarker"/>: every answer names <c>be-django</c>, so the run fails with <c>STACK_PROFILE_INVALID</c>.</item>
/// </list>
/// </summary>
public sealed class FakeStackAdvisorResponder : IFakeAgentResponder
{
    public const string AspNetMarker = "[fake-advice:aspnet]";
    public const string NothingFitsMarker = "[fake-advice:nothing-fits]";
    public const string InvalidOnceMarker = "[fake-advice:invalid-once]";
    public const string InvalidMarker = "[fake-advice:invalid]";

    public string Agent => SdlcAgents.StackAdvisor;

    public string Respond(LlmRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var brief = FakePrompt.Tag(request, "brief");
        var feedback = FakePrompt.Tag(request, "feedback");
        var corrective = feedback.Contains(StackAdvisor.RejectedPrefix, StringComparison.Ordinal);
        bool Has(string marker) => brief.Contains(marker, StringComparison.Ordinal);
        if (Has(NothingFitsMarker))
        {
            return JsonSerializer.Serialize(new
            {
                fits = false,
                summary = "The brief describes firmware for a sensor. The catalog has web stacks only, so nothing in it fits.",
                uncovered = new[] { new { part = "Device firmware", note = "No catalog option builds or ships firmware." } },
            });
        }

        var aspNet = Has(AspNetMarker);
        var backend = Has(InvalidMarker) || (Has(InvalidOnceMarker) && !corrective) ? "be-django" : aspNet ? "be-aspnet" : StackIds.None;
        var revised = feedback.Length > 0 && !corrective ? $" Revised after review feedback: {FakePrompt.FirstSentence(feedback)}" : string.Empty;
        return JsonSerializer.Serialize(new
        {
            fits = true,
            summary = (aspNet
                ? "A React single-page app with an ASP.NET Core API and PostgreSQL suits the brief."
                : "One Next.js app with PostgreSQL covers the pages, the server code and the data in one deployment.") + revised,
            layers = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                [StackChoices.Frontend] = aspNet
                    ? Pick("fe-react-vite", "The app is behind a sign-in, so it needs no server rendering.", ("fe-angular", "A structured choice for a larger team."))
                    : Pick(StackIds.NextJs, "It serves the pages and the server code from one app."),
                [StackChoices.Backend] = Pick(backend, aspNet ? "The brief asks for a .NET API." : "Next.js runs the server code, so there's no separate API."),
                [StackChoices.Data] = aspNet
                    ? Pick("data-efcore-postgres", "The data is relational, and EF Core goes with ASP.NET Core.")
                    : Pick("data-prisma", "The data is relational, with typed queries.", ("data-drizzle", "Closer to SQL.")),
                [StackChoices.FrontendHost] = Pick("deploy-vercel", "It runs the frontend with previews for each branch.", ("deploy-netlify", "It has previews too.")),
                [StackChoices.BackendHost] = aspNet
                    ? Pick("deploy-render", "It runs the API as a container.", ("deploy-railway", "It runs containers too."))
                    : Pick(StackIds.None, "There's no separate API to host."),
                [StackChoices.DatabaseHost] = aspNet
                    ? Pick("render-postgres", "It sits beside the API.", ("railway-postgres", "It suits an API on Railway."))
                    : Pick(StackIds.SupabaseHost, "Managed PostgreSQL with backups."),
            },
            originModel = (string?)null,
            uncovered = Array.Empty<object>(),
            differentStack = (string?)null,
        });
    }

    private static object Pick(string option, string reason, params (string Option, string Reason)[] alternatives) =>
        new { option, reason, alternatives = alternatives.Select(a => new { option = a.Option, reason = a.Reason }) };
}
