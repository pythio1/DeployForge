
using DeployForge.Application.Projects;
using DeployForge.Domain.Entities;

namespace DeployForge.UnitTests;

public class GetProjectsTests
{
    [Fact]
    public async Task ExecuteAsync_ShouldReturnAllProjects()
    {
        // Arrange
        var repository = new FakeProjectRepository();
        var ownerId = Guid.NewGuid();

        var firstProject = new Project(
            ownerId,
            "DeployForge",
            "https://github.com/user/deployforge");

        var secondProject = new Project(
            ownerId,
            "AnotherProject",
            "https://github.com/user/another-project");

        await repository.AddAsync(firstProject);
        await repository.AddAsync(secondProject);

        var useCase = new GetProjects(repository);

        // Act
        var projects = await useCase.ExecuteAsync(ownerId);

        // Assert
        Assert.Equal(2, projects.Count);
        Assert.Contains(projects, p => p.Id == firstProject.Id);
        Assert.Contains(projects, p => p.Id == secondProject.Id);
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
