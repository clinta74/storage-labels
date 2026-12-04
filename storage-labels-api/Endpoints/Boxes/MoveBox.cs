using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using StorageLabelsApi.Datalayer;
using StorageLabelsApi.DataLayer.Models;
using StorageLabelsApi.Logging;
using StorageLabelsApi.Models.DTO.Box;

namespace StorageLabelsApi.Endpoints.Boxes;

internal partial class BoxEndpoints
{
    private static async Task<Results<Ok<BoxResponse>, NotFound<string>, ValidationProblem, ProblemHttpResult>> MoveBox(HttpContext context, [FromRoute] Guid boxId, [FromBody] MoveBoxRequest request, [FromServices] StorageLabelsDbContext dbContext, [FromServices] TimeProvider timeProvider, [FromServices] ILogger<BoxEndpoints> logger, CancellationToken cancellationToken)
    {
        var userId = context.GetUserId();

        // Null when the box is missing or the user cannot edit its current location.
        var boxCode = await dbContext.Boxes
            .AsNoTracking()
            .Where(b => b.BoxId == boxId)
            .Where(b => b.Location.UserLocations.Any(ul => ul.UserId == userId &&
                (ul.AccessLevel == AccessLevels.Edit || ul.AccessLevel == AccessLevels.Owner)))
            .Select(b => b.Code)
            .FirstOrDefaultAsync(cancellationToken);

        if (boxCode is null)
        {
            return TypedResults.NotFound($"Box with id ({boxId}) not found or you don't have permission to move it.");
        }

        var userCanAccessDestinationLocation = await dbContext.Locations
            .AsNoTracking()
            .Where(l => l.LocationId == request.DestinationLocationId)
            .Where(l => l.UserLocations.Any(ul => ul.UserId == userId &&
                (ul.AccessLevel == AccessLevels.Edit || ul.AccessLevel == AccessLevels.Owner)))
            .AnyAsync(cancellationToken);

        if (!userCanAccessDestinationLocation)
        {
            logger.NoAccessToLocation(userId, request.DestinationLocationId);
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(MoveBoxRequest.DestinationLocationId)] = [$"Destination location with id ({request.DestinationLocationId}) not found or you don't have edit permission for it."]
            });
        }

        if (request.NewCode is not null && string.IsNullOrWhiteSpace(request.NewCode))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(MoveBoxRequest.NewCode)] = ["New code cannot be blank."]
            });
        }

        var code = request.NewCode ?? boxCode;

        var hasBoxCodeInDestination = await dbContext.Boxes
            .AsNoTracking()
            .Where(b => b.Code == code)
            .Where(b => b.LocationId == request.DestinationLocationId)
            .Where(b => b.BoxId != boxId)
            .AnyAsync(cancellationToken);

        if (hasBoxCodeInDestination)
        {
            return TypedResults.Problem($"A box with the code {code} already exists in the destination location", statusCode: 409);
        }

        var dateTime = timeProvider.GetUtcNow();

        // ExecuteUpdateAsync bypasses SaveChanges, so a unique violation surfaces as a bare
        // PostgresException rather than wrapped in DbUpdateException.
        try
        {
            await dbContext.Boxes
                .Where(b => b.BoxId == boxId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(b => b.LocationId, request.DestinationLocationId)
                    .SetProperty(b => b.Code, code)
                    .SetProperty(b => b.Updated, dateTime),
                    cancellationToken);
        }
        catch (PostgresException ex) when (ex is
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: StorageLabelsDbContext.BoxCodeLocationIndex })
        {
            return TypedResults.Problem($"A box with the code {code} already exists in the destination location", statusCode: 409);
        }

        var updatedBox = await dbContext.Boxes
            .AsNoTracking()
            .FirstAsync(b => b.BoxId == boxId, cancellationToken);

        var itemCount = await dbContext.Items
            .AsNoTracking()
            .Where(i => i.BoxId == boxId)
            .CountAsync(cancellationToken);

        return TypedResults.Ok(new BoxResponse(updatedBox, itemCount));
    }
}
