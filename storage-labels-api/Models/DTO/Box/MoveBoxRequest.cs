namespace StorageLabelsApi.Models.DTO.Box;

/// <param name="DestinationLocationId">The location to move the box into.</param>
/// <param name="NewCode">
/// Optional replacement code, applied in the same update as the move. Used when the box's
/// current code is already taken in the destination and the box is getting a new label.
/// </param>
public record MoveBoxRequest(
    long DestinationLocationId,
    string? NewCode = null
);
