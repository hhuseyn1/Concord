using Concord.Domain.Exceptions;
using Microsoft.AspNetCore.SignalR;

namespace Concord.API.Hubs;

/// <summary>
/// Sends clients the message of an expected error. Anything else is logged by SignalR and reaches clients as a fixed message.
/// </summary>
public class HubErrorFilter : IHubFilter
{
    public async ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext invocationContext, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        try
        {
            return await next(invocationContext);
        }
        catch (Exception ex) when (ex is ParameterValidationException or UnauthorizedAccessException
            or AlreadyExistsException or NotFoundException or ForbiddenException)
        {
            throw new HubException(ex.Message);
        }
    }
}
