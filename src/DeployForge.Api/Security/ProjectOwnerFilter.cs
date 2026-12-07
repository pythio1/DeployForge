using DeployForge.Application.Projects;

namespace DeployForge.Api.Security;

public sealed class ProjectOwnerFilter(IProjectRepository projectRepository)
    : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var httpContext = context.HttpContext;
        var routeValue = httpContext.Request.RouteValues["projectId"] ??
                         httpContext.Request.RouteValues["id"];

        if (!Guid.TryParse(routeValue?.ToString(), out var projectId))
            return Results.BadRequest();

        var project = await projectRepository.GetByIdAsync(
            projectId,
            httpContext.RequestAborted);

        if (project is null)
            return Results.NotFound();

        if (project.OwnerId != httpContext.User.GetRequiredUserId())
            return Results.Forbid();

        return await next(context);
    }
}
