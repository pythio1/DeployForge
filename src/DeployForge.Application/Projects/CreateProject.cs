using DeployForge.Domain.Entities;

namespace DeployForge.Application.Projects;

public sealed class CreateProject(
    IProjectRepository projectRepository)
{
    public async Task<Guid> ExecuteAsync(
        Guid ownerId,
        string name,
        string repositoryUrl,
        CancellationToken cancellationToken = default)
    {
        var project = new Project(ownerId, name, repositoryUrl);

        await projectRepository.AddAsync(project, cancellationToken);

        return project.Id;
    }
}
