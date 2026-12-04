using FluentValidation;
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
    private static async Task<Results<Ok<BoxResponse>, NotFound<string>, ValidationProblem, ProblemHttpResult>> UpdateBox(HttpContext context, [FromRoute] Guid boxId, BoxRequest request, [FromServices] StorageLabelsDbContext dbContext, [FromServices] TimeProvider timeProvider, [FromServices] ILogger<BoxEndpoints> logger, CancellationToken cancellationToken)
    {
        var userId = context.GetUserId();

        var validation = await new UpdateBoxValidator().ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return TypedResults.ValidationProblem(validation.ToDictionary());
        }

        // The box's current location must be editable too, not just the one in the request --
        // otherwise anyone who can edit one location could rewrite any box by id and pull it
        // into their own. Missing and not-yours answer the same, so ids can't be probed.
        var userCanEditBox = await dbContext.Boxes
            .AsNoTracking()
            .Where(b => b.BoxId == boxId)
            .Where(b => b.Location.UserLocations.Any(ul => ul.UserId == userId && ul.AccessLevel >= AccessLevels.Edit))
            .AnyAsync(cancellationToken);

        if (!userCanEditBox)
        {
            return TypedResults.NotFound($"Box with id {boxId} not found or you don't have permission to edit it.");
        }

        var userCanAccessLocation = await dbContext.UserLocations
            .AsNoTracking()
            .Where(ul => ul.LocationId == request.LocationId)
            .Where(ul => ul.UserId == userId)
            .Where(ul => ul.AccessLevel >= AccessLevels.Edit)
            .AnyAsync(cancellationToken);

        if (!userCanAccessLocation)
        {
            logger.NoAccessToLocation(userId, request.LocationId);
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { [nameof(Location)] = [$"User cannot add box to location ({request.LocationId})."] });
        }

        var hasBoxCodeInLocation = await dbContext.Boxes
            .AsNoTracking()
            .Where(box => box.Code == request.Code)
            .Where(box => box.LocationId == request.LocationId)
            .Where(box => box.BoxId != boxId)
            .AnyAsync(cancellationToken);

        if (hasBoxCodeInLocation)
        {
            return TypedResults.Problem($"A box with the code {request.Code} already exists in this location", statusCode: 409);
        }

        var dateTime = timeProvider.GetUtcNow();

        // ExecuteUpdateAsync bypasses SaveChanges, so a unique violation surfaces as a bare
        // PostgresException rather than wrapped in DbUpdateException.
        try
        {
            await dbContext.Boxes
                .Where(b => b.BoxId == boxId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(b => b.Code, request.Code)
                    .SetProperty(b => b.Name, request.Name)
                    .SetProperty(b => b.Description, request.Description)
                    .SetProperty(b => b.ImageUrl, request.ImageUrl)
                    .SetProperty(b => b.ImageMetadataId, request.ImageMetadataId)
                    .SetProperty(b => b.LocationId, request.LocationId)
                    .SetProperty(b => b.Updated, dateTime),
                    cancellationToken);
        }
        catch (PostgresException ex) when (ex is
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: StorageLabelsDbContext.BoxCodeLocationIndex })
        {
            return TypedResults.Problem($"A box with the code {request.Code} already exists in this location", statusCode: 409);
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

    private sealed class UpdateBoxValidator : AbstractValidator<BoxRequest>
    {
        public UpdateBoxValidator()
        {
            RuleFor(x => x.Code).NotEmpty();
            RuleFor(x => x.Name).NotEmpty();
        }
    }
}
