using System.Threading.RateLimiting;

namespace Concord.API.Configs;

public static class RateLimitingConfig
{
    public static IServiceCollection AddRateLimitingServices(this IServiceCollection services, IWebHostEnvironment environment)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            if (environment.IsDevelopment())
            {
                options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(_ => RateLimitPartition.GetNoLimiter("dev"));
                return;
            }

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
            {
                var routeKey = GetRouteKey(httpContext);

                return routeKey switch
                {
                    "POST Api/V1.0/Login" or "POST Api/V1.0/Login/TwoFactor" =>
                        RateLimitPartition.GetFixedWindowLimiter(
                            $"login:{GetClientIp(httpContext)}",
                            _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }),

                    "POST Api/V1.0/Register" =>
                        RateLimitPartition.GetFixedWindowLimiter(
                            $"register:{GetClientIp(httpContext)}",
                            _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }),

                    "POST Api/V1.0/Forgot-password" =>
                        RateLimitPartition.GetFixedWindowLimiter(
                            $"forgot-password:{GetClientIp(httpContext)}",
                            _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }),

                    "POST Api/V1.0/Resend-verification-email" =>
                        RateLimitPartition.GetFixedWindowLimiter(
                            $"resend-verification:{GetClientIp(httpContext)}",
                            _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }),

                    "POST Api/V1.0/Reset-password" =>
                        RateLimitPartition.GetFixedWindowLimiter(
                            $"reset-password:{GetClientIp(httpContext)}",
                            _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }),

                    "POST Api/V1.0/Verify-email" =>
                        RateLimitPartition.GetFixedWindowLimiter(
                            $"verify-email:{GetClientIp(httpContext)}",
                            _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }),

                    "POST Api/V1.0/Me:Change-password" or
                    "DELETE Api/V1.0/Users/Me" or
                    "POST Api/V1.0/QrLogin/Requests/{userCode}/Approve" or
                    "POST Api/V1.0/Me/TwoFactor/Setup" or
                    "POST Api/V1.0/Me/TwoFactor/Enable" or
                    "POST Api/V1.0/Me/TwoFactor/Disable" or
                    "POST Api/V1.0/Me/TwoFactor/Recovery-Codes" =>
                        RateLimitPartition.GetFixedWindowLimiter(
                            $"password-check:{GetUserOrIp(httpContext)}",
                            _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }),

                    "POST Api/V1.0/Servers/{serverId:guid}/Channels/{channelId:guid}/Messages" or
                    "POST Api/V1.0/Servers/{serverId:guid}/Channels/{channelId:guid}/Messages/{messageId:guid}/Forward" or
                    "POST Api/V1.0/DirectMessages/Conversations/{conversationId:guid}/Messages" or
                    "POST Api/V1.0/DirectMessages/Conversations/{conversationId:guid}/Messages/{messageId:guid}/Forward" =>
                        RateLimitPartition.GetFixedWindowLimiter(
                            $"send-message:{GetUserOrIp(httpContext)}",
                            _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromSeconds(10), QueueLimit = 0 }),

                    "POST Api/V1.0/Friends/Requests/{targetUserId:guid}" =>
                        RateLimitPartition.GetFixedWindowLimiter(
                            $"friend-request:{GetUserOrIp(httpContext)}",
                            _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }),

                    "GET Api/V1.0/Search/Messages" or
                    "GET Api/V1.0/Users/Search" or
                    "GET Api/V1.0/DirectMessages/Conversations/{conversationId:guid}/Messages/Search" =>
                        RateLimitPartition.GetFixedWindowLimiter(
                            $"search:{GetUserOrIp(httpContext)}",
                            _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromSeconds(10), QueueLimit = 0 }),

                    "POST Api/V1.0/Files/Avatar" or
                    "POST Api/V1.0/Files/ServerIcon" or
                    "POST Api/V1.0/Files/Attachment" =>
                        RateLimitPartition.GetFixedWindowLimiter(
                            $"file-upload:{GetUserOrIp(httpContext)}",
                            _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }),

                    "POST Api/V1.0/QrLogin/Sessions" or
                    "GET Api/V1.0/QrLogin/Sessions/Status" or
                    "GET Api/V1.0/QrLogin/Requests/{userCode}" or
                    "POST Api/V1.0/QrLogin/Requests/{userCode}/Deny" =>
                        RateLimitPartition.GetFixedWindowLimiter(
                            $"qr-login:{GetUserOrIp(httpContext)}",
                            _ => new FixedWindowRateLimiterOptions { PermitLimit = 90, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }),

                    "POST Api/V1.0/Voice/Webhook" =>
                        RateLimitPartition.GetFixedWindowLimiter(
                            $"voice-webhook:{GetClientIp(httpContext)}",
                            _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }),

                    "POST Api/V1.0/Servers/Join/{inviteCode}" =>
                        RateLimitPartition.GetFixedWindowLimiter(
                            $"join-server:{GetUserOrIp(httpContext)}",
                            _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }),

                    "POST Api/V1.0/Reports" =>
                        RateLimitPartition.GetFixedWindowLimiter(
                            $"report:{GetUserOrIp(httpContext)}",
                            _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }),

                    "POST Api/V1.0/Servers" or
                    "POST Api/V1.0/Servers/{serverId:guid}/Channels" or
                    "POST Api/V1.0/Servers/{serverId:guid}/Invites" or
                    "POST Api/V1.0/Servers/{serverId:guid}/Roles" or
                    "POST Api/V1.0/DirectMessages/Conversations/{userId:guid}" or
                    "POST Api/V1.0/DirectMessages/Conversations/{conversationId:guid}/Calls" =>
                        RateLimitPartition.GetFixedWindowLimiter(
                            $"create:{GetUserOrIp(httpContext)}",
                            _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }),

                    "POST Api/V1.0/Stars/Transfer" or
                    "POST Api/V1.0/Stars/PremiumTrial/Activate" or
                    "POST Api/V1.0/Stars/Purchases/CheckoutSession" or
                    "POST Api/V1.0/Billing/CheckoutSession" or
                    "POST Api/V1.0/Billing/PortalSession" =>
                        RateLimitPartition.GetFixedWindowLimiter(
                            $"payment:{GetUserOrIp(httpContext)}",
                            _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }),

                    "GET Api/V1.0/Register/Username-available" =>
                        RateLimitPartition.GetFixedWindowLimiter(
                            $"username-available:{GetClientIp(httpContext)}",
                            _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }),

                    // The apps sign out when a refresh fails, so this must not be reached in normal use.
                    "POST Api/V1.0/Refresh" =>
                        RateLimitPartition.GetFixedWindowLimiter(
                            $"refresh:{GetClientIp(httpContext)}",
                            _ => new FixedWindowRateLimiterOptions { PermitLimit = 300, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }),

                    // Images and videos in a channel each open a link of their own.
                    "GET Api/V1.0/Files/Attachment/Content/{token}" =>
                        RateLimitPartition.GetFixedWindowLimiter(
                            $"attachment-content:{GetClientIp(httpContext)}",
                            _ => new FixedWindowRateLimiterOptions { PermitLimit = 1200, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }),

                    "POST Api/V1.0/Billing/Webhook" =>
                        RateLimitPartition.GetFixedWindowLimiter(
                            $"billing-webhook:{GetClientIp(httpContext)}",
                            _ => new FixedWindowRateLimiterOptions { PermitLimit = 300, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }),

                    // Health checks, and requests that match no route.
                    "" or "GET /health/live" or "GET /health/ready" => RateLimitPartition.GetNoLimiter("none"),

                    _ =>
                        RateLimitPartition.GetFixedWindowLimiter(
                            $"default:{GetUserOrIp(httpContext)}",
                            _ => new FixedWindowRateLimiterOptions { PermitLimit = 600, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })
                };
            });
        });

        return services;
    }

    private static string GetRouteKey(HttpContext httpContext)
    {
        var routePattern = (httpContext.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
        return routePattern is null ? string.Empty : $"{httpContext.Request.Method} {routePattern}";
    }

    private static string GetClientIp(HttpContext httpContext) =>
        httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static string GetUserOrIp(HttpContext httpContext) =>
        httpContext.User.Identity?.IsAuthenticated == true
            ? httpContext.User.FindFirst("sub")?.Value ?? GetClientIp(httpContext)
            : GetClientIp(httpContext);
}
