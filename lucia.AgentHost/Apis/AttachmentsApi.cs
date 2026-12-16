using System.Security.Claims;
using lucia.AgentHost.Attachments;
using lucia.AgentHost.Auth;
using lucia.Agents.Auth;
using Microsoft.AspNetCore.Http.Features;

namespace lucia.AgentHost.Apis;

/// <summary>
/// Members attach files to chat messages by uploading each one first: the body is the file and
/// <c>name</c> its file name. The reply's <c>id</c> goes in the conversation request's
/// <c>attachments</c>. Files belong to the member who uploaded them and are deleted after a week.
/// </summary>
public static class AttachmentsApi
{
    public static IServiceCollection AddLuciaAttachments(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(AttachmentOptions.SectionName).Get<AttachmentOptions>() ?? new AttachmentOptions();
        services.AddSingleton(sp => new AttachmentStore(options, sp.GetService<TimeProvider>() ?? TimeProvider.System));
        return services;
    }

    public static IEndpointRouteBuilder MapAttachmentsApi(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/me/attachments", async (string? name, HttpContext http, ClaimsPrincipal user, AttachmentStore store, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return Results.BadRequest(new { error = "Send the file name as ?name=." });
            }
            var tooLarge = Results.Json(new { error = new AttachmentTooLargeException(store.Options.MaxBytes).Message }, statusCode: StatusCodes.Status413PayloadTooLarge);
            if (http.Request.ContentLength > store.Options.MaxBytes)
            {
                return tooLarge;
            }
            // Kestrel's default body limit is far below an attachment's.
            if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            {
                limit.MaxRequestBodySize = store.Options.MaxBytes + 1;
            }

            try
            {
                var saved = await store.SaveAsync(user.FindFirst(LuciaClaims.MemberId)!.Value, name, http.Request.ContentType, http.Request.Body, ct)
                    .ConfigureAwait(false);
                return Results.Ok(new
                {
                    id = saved.Id,
                    name = saved.Name,
                    mediaType = saved.MediaType,
                    size = saved.Size,
                    kind = saved.Kind.ToString().ToLowerInvariant(),
                    pages = saved.Pages,
                    textLength = saved.TextLength,
                });
            }
            catch (AttachmentTooLargeException)
            {
                return tooLarge;
            }
            catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                return tooLarge;
            }
        })
        .RequireAuthorization(LuciaAuthorization.MemberPolicy)
        .WithTags("Family Member");

        return endpoints;
    }
}
