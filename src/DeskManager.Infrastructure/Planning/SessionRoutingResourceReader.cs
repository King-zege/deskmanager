using DeskManager.Core.Resources;

namespace DeskManager.Infrastructure.Planning;

public sealed class SessionRoutingResourceReader(string libraryRoot, TimeSpan webTimeout) : IResourceContentReader
{
    public async Task<ResourceReadResult> ReadApprovedAsync(ApprovedResource resource, CancellationToken cancellationToken)
    {
        var session = new ResourceAuthorizationSession(resource.PlanningSessionId, resource.IsApproved ? [resource.Resource.Id] : []);
        if (resource.Resource.Kind == DeskManager.Core.Domain.ResourceKind.Url)
        {
            using var reader = new Resources.PublicWebResourceReader(session, webTimeout);
            return await reader.ReadApprovedAsync(resource, cancellationToken).ConfigureAwait(false);
        }

        return await new Resources.LocalResourceContentReader(libraryRoot, session)
            .ReadApprovedAsync(resource, cancellationToken).ConfigureAwait(false);
    }
}
