
using DeployForge.Application.Projects;
using DeployForge.Domain.Entities;

namespace DeployForge.UnitTests;

public class CreateProjectTests
{
    [Fact]
    public async Task ExecuteAsync_ShouldNotSaveProject_WhenNameIsEmpty()
    {
        // Arrange
        var repository = new FakeProjectRepository();
        var useCase = new CreateProject(repository);
        var ownerId = Guid.NewGuid();

        // Act
        await Assert.ThrowsAsync<ArgumentException>(() =>
        useCase.ExecuteAsync(
            ownerId,
            " ",
            "https://github.com/user/deployforge"));

        // Assert
        var projects = await repository.GetAllByOwnerIdAsync(ownerId);
        Assert.Empty(projects);
    }
    [Fact]
    public async Task ExecuteAsync_ShouldCreateProjectAndSaveItToRepository()
    {
        // Arrange
        var repository = new FakeProjectRepository();
        var useCase = new CreateProject(repository);

        const string name = "DeployForge";
        const string repositoryUrl = "https://github.com/user/deployforge";
        var ownerId = Guid.NewGuid();

        // Act
        var projectId = await useCase.ExecuteAsync(ownerId, name, repositoryUrl);

        // Assert
        var savedProject = await repository.GetByIdAsync(projectId);

        Assert.NotEqual(Guid.Empty, projectId);
        Assert.NotNull(savedProject);
        Assert.Equal(name, savedProject.Name);
        Assert.Equal(repositoryUrl, savedProject.RepositoryUrl);
        Assert.Equal(ownerId, savedProject.OwnerId);
    }

    private sealed class FakeProjectRepository : IProjectRepository
    {
        private readonly List<Project> _projects = [];

        public Task AddAsync(
            Project project,
            CancellationToken cancellationToken = default)
        {
            _projects.Add(project);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<Project>> GetAllByOwnerIdAsync(
            Guid ownerId,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<Project> result = _projects
                .Where(project => project.OwnerId == ownerId)
                .ToList();
            return Task.FromResult(result);
        }

        public Task<Project?> GetByIdAsync(
            Guid id,
            CancellationToken cancellationToken = default)
        {
            var project = _projects.FirstOrDefault(p => p.Id == id);
            return Task.FromResult(project);
        }
    }
}
