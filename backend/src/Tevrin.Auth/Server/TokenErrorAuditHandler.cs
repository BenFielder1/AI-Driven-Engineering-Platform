using Microsoft.AspNetCore;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Server;
using Tevrin.Auth.Hardening;
using Tevrin.Domain.Common;
using Tevrin.Infrastructure.Persistence;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace Tevrin.Auth.Server;

/// <summary>
/// FR-477: every refused token request is counted by reason, and a failed client authentication (<c>invalid_client</c>)
/// writes the audit event <see cref="EventTypes.AppClientAuthFailed"/> with the claimed client id and the caller's
/// address. Never the secret or the request body. A failed write is logged and doesn't change the answer.
/// </summary>
public sealed partial class TokenErrorAuditHandler(TevrinDbContext db, TimeProvider time, ILogger<TokenErrorAuditHandler> logger)
    : IOpenIddictServerHandler<ProcessErrorContext>
{
    /// <summary>The actor of an audit event written for a client (<c>client:&lt;client_id&gt;</c>).</summary>
    public const string ClientActorPrefix = "client:";

    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ProcessErrorContext>()
            .UseScopedHandler<TokenErrorAuditHandler>()
            .SetOrder(int.MinValue + 100_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(ProcessErrorContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.EndpointType != OpenIddictServerEndpointType.Token)
        {
            return;
        }

        AuthTelemetry.TokenRefused(context.Error ?? Errors.InvalidRequest);
        if (context.Error != Errors.InvalidClient)
        {
            return;
        }

        var clientId = ClientIdentity.Bound(context.Request?.ClientId);
        var address = context.Transaction.GetHttpRequest()?.HttpContext.Connection.RemoteIpAddress?.ToString();
        try
        {
            db.AddHostEvent(
                EventTypes.AppClientAuthFailed,
                new { clientId, ipAddress = address },
                ClientActorPrefix + (clientId ?? "unknown"),
                time.GetUtcNow());
            await db.SaveChangesAsync(context.CancellationToken);
        }
        catch (Exception ex) when (ex is DbUpdateException or InvalidOperationException or Npgsql.NpgsqlException)
        {
            LogAuditFailed(logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Couldn't write the failed client authentication audit event.")]
    private static partial void LogAuditFailed(ILogger logger, Exception exception);
}
