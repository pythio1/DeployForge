using DeployForge.Domain.Entities;

namespace DeployForge.Application.Projects;

public sealed class GetProjects(
    IProjectRepository projectRepository)
{
    public Task<IReadOnlyList<Project>> ExecuteAsync(
        Guid ownerId,
        CancellationToken cancellationToken = default)
    {
        return projectRepository.GetAllByOwnerIdAsync(ownerId, cancellationToken);
    }
}
