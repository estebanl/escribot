using System.Globalization;
using System.Threading.RateLimiting;
using Escribot.Api.Auth;
using Microsoft.AspNetCore.Http.Features;

namespace Escribot.Api.Hosting;

/// <summary>An endpoint that accepts a larger request body than <see cref="RequestLimits.DefaultApiBodyBytes"/>.</summary>
internal sealed record BodySizeLimit(long Bytes);

/// <summary>
/// Limits on every <c>/api</c> request, ahead of anything that reads the body: a request
/// body size (1 MB unless the endpoint says otherwise) and a request rate per client
/// address. The API runs as one replica, so a few huge or rapid requests must not be able
/// to slow it down for everyone.
/// </summary>
internal static class RequestLimits
{
    public const long DefaultApiBodyBytes = 1024 * 1024;

    /// <summary>For endpoints that take an uploaded image as a data URL (2 MB, base64-encoded).</summary>
    public const long ImageBodyBytes = 4 * 1024 * 1024;

    /// <summary>For a backup file, which carries its images inline.</summary>
    public const long BackupBodyBytes = 30 * 1024 * 1024;

    /// <summary>Requests per minute one client address may make to <c>/api</c>.</summary>
    public const int ApiRequestsPerMinute = 600;

    private static readonly PathString Api = "/api";
    private static readonly PathString StripeWebhook = "/api/stripe/webhook";

    public static TBuilder WithBodySizeLimit<TBuilder>(this TBuilder builder, long bytes)
        where TBuilder : IEndpointConventionBuilder => builder.WithMetadata(new BodySizeLimit(bytes));

    public static IHostApplicationBuilder AddRequestLimits(this IHostApplicationBuilder builder)
    {
        builder.Services.AddRateLimiter(options =>
        {
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                var request = context.Request;
                var address = context.Connection.RemoteIpAddress;
                // Stripe is not a visitor, and without an address (in-process tests) there is no client to count.
                if (!request.Path.StartsWithSegments(Api) || request.Path.StartsWithSegments(StripeWebhook) || address is null)
                {
                    return RateLimitPartition.GetNoLimiter(string.Empty);
                }

                return RateLimitPartition.GetFixedWindowLimiter(address.ToString(), _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = ApiRequestsPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                });
            });
            options.OnRejected = (context, cancellationToken) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                }

                return new ValueTask(ApiResults.WriteErrorAsync(context.HttpContext, StatusCodes.Status429TooManyRequests, "Too many requests. Please try again later."));
            };
        });

        return builder;
    }

    /// <summary>Call after the security headers and before anything that reads a request body.</summary>
    public static WebApplication UseRequestLimits(this WebApplication app)
    {
        app.UseRateLimiter();
        app.Use((context, next) =>
        {
            if (!context.Request.Path.StartsWithSegments(Api))
            {
                return next(context);
            }

            var limit = context.GetEndpoint()?.Metadata.GetMetadata<BodySizeLimit>()?.Bytes ?? DefaultApiBodyBytes;
            if (context.Request.ContentLength > limit)
            {
                return ApiResults.WriteErrorAsync(context, StatusCodes.Status413PayloadTooLarge, "The request is too large.");
            }

            // A body without a declared length is cut off by the server at the same size.
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } feature)
            {
                feature.MaxRequestBodySize = limit;
            }

            return next(context);
        });

        return app;
    }
}
