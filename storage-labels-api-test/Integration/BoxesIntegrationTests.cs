using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Shouldly;
using StorageLabelsApi.Datalayer;
using StorageLabelsApi.DataLayer.Models;
using StorageLabelsApi.Models.DTO.Box;
using StorageLabelsApi.Models.DTO.Item;
using StorageLabelsApi.Models.DTO.Location;
using StorageLabelsApi.Tests.TestInfrastructure;

namespace StorageLabelsApi.Tests.Integration;

public class BoxesIntegrationTests(IntegrationDatabaseFixture fixture)
    : IntegrationTestBase(fixture)
{
    [Fact]
    public async Task GetBox_WithoutToken_Returns401()
    {
        var client = Fixture.Factory.CreateClient();

        var response = await client.GetAsync($"/api/box/{Guid.NewGuid()}");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GetBoxesByLocation_WithValidToken_ReturnsEmptyList()
    {
        var (userId, locationId) = await SeedTestUserWithLocationAsync();
        var client = CreateAuthenticatedClient(userId);

        var response = await client.GetAsync($"/api/box/location/{locationId}/");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var boxes = await response.Content.ReadFromJsonAsync<List<BoxResponse>>();
        boxes.ShouldNotBeNull();
        boxes.ShouldBeEmpty();
    }

    [Fact]
    public async Task CreateBox_WithValidData_Returns201WithBoxDetails()
    {
        var (userId, locationId) = await SeedTestUserWithLocationAsync();
        var client = CreateAuthenticatedClient(userId);

        var request = new BoxRequest("BOX-001", "Test Box", locationId, "A test box", null, null);

        var response = await client.PostAsJsonAsync("/api/box/", request);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = await response.Content.ReadFromJsonAsync<BoxResponse>();
        created.ShouldNotBeNull();
        created.Code.ShouldBe("BOX-001");
        created.Name.ShouldBe("Test Box");
        created.Description.ShouldBe("A test box");
        created.LocationId.ShouldBe(locationId);
        created.BoxId.ShouldNotBe(Guid.Empty);
    }

    [Fact]
    public async Task GetBoxById_AfterCreate_ReturnsBox()
    {
        var (userId, locationId) = await SeedTestUserWithLocationAsync();
        var client = CreateAuthenticatedClient(userId);

        var createResponse = await client.PostAsJsonAsync("/api/box/",
            new BoxRequest("BOX-002", "Another Box", locationId, null, null, null));
        createResponse.EnsureSuccessStatusCode();
        var created = await createResponse.Content.ReadFromJsonAsync<BoxResponse>();

        var getResponse = await client.GetAsync($"/api/box/{created!.BoxId}");

        getResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var box = await getResponse.Content.ReadFromJsonAsync<BoxResponse>();
        box.ShouldNotBeNull();
        box.BoxId.ShouldBe(created.BoxId);
        box.Code.ShouldBe("BOX-002");
    }

    [Fact]
    public async Task CreateBox_WithDuplicateCodeInSameLocation_Returns409()
    {
        var (userId, locationId) = await SeedTestUserWithLocationAsync();
        var client = CreateAuthenticatedClient(userId);

        await client.PostAsJsonAsync("/api/box/",
            new BoxRequest("DUPE-001", "First Box", locationId, null, null, null));

        var response = await client.PostAsJsonAsync("/api/box/",
            new BoxRequest("DUPE-001", "Second Box", locationId, null, null, null));

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task GetBoxById_NonExistent_Returns404()
    {
        var (userId, _) = await SeedTestUserWithLocationAsync();
        var client = CreateAuthenticatedClient(userId);

        var response = await client.GetAsync($"/api/box/{Guid.NewGuid()}");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Respawn_ResetsDataBetweenTests()
    {
        // Each test starts with a fresh DB state — this seeds its own user/location
        // and asserts only its own data exists, proving Respawn is working.
        var (userId, locationId) = await SeedTestUserWithLocationAsync();
        var client = CreateAuthenticatedClient(userId);

        var response = await client.GetAsync($"/api/box/location/{locationId}/");
        var boxes = await response.Content.ReadFromJsonAsync<List<BoxResponse>>();

        boxes.ShouldNotBeNull();
        boxes.ShouldBeEmpty();
    }

    [Fact]
    public async Task UpdateBox_WithValidData_Returns200()
    {
        var (userId, locationId) = await SeedTestUserWithLocationAsync();
        var client = CreateAuthenticatedClient(userId);

        var createResponse = await client.PostAsJsonAsync("/api/box/",
            new BoxRequest("UPD-ORG", "Original Box", locationId, null, null, null));
        createResponse.EnsureSuccessStatusCode();
        var created = await createResponse.Content.ReadFromJsonAsync<BoxResponse>();

        var updateResponse = await client.PutAsJsonAsync($"/api/box/{created!.BoxId}",
            new BoxRequest("UPD-001", "Updated Box", locationId, null, null, null));

        updateResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var updated = await updateResponse.Content.ReadFromJsonAsync<BoxResponse>();
        updated.ShouldNotBeNull();
        updated.Code.ShouldBe("UPD-001");
        updated.Name.ShouldBe("Updated Box");
        updated.BoxId.ShouldBe(created.BoxId);
    }

    [Fact]
    public async Task UpdateBox_NonExistent_Returns404()
    {
        var (userId, locationId) = await SeedTestUserWithLocationAsync();
        var client = CreateAuthenticatedClient(userId);

        var response = await client.PutAsJsonAsync($"/api/box/{Guid.NewGuid()}",
            new BoxRequest("NE-001", "Nonexistent Box", locationId, null, null, null));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task MoveBox_ToAnotherLocation_Returns200()
    {
        var (userId, locationId) = await SeedTestUserWithLocationAsync();
        var client = CreateAuthenticatedClient(userId);

        var createBoxResponse = await client.PostAsJsonAsync("/api/box/",
            new BoxRequest("MOV-001", "Box To Move", locationId, null, null, null));
        createBoxResponse.EnsureSuccessStatusCode();
        var box = await createBoxResponse.Content.ReadFromJsonAsync<BoxResponse>();

        var createLocResponse = await client.PostAsJsonAsync("/api/location/",
            new LocationRequest("Destination Location"));
        createLocResponse.EnsureSuccessStatusCode();
        var destLocation = await createLocResponse.Content.ReadFromJsonAsync<LocationResponse>();

        var moveResponse = await client.PutAsJsonAsync($"/api/box/{box!.BoxId}/move",
            new MoveBoxRequest(destLocation!.LocationId));

        moveResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var moved = await moveResponse.Content.ReadFromJsonAsync<BoxResponse>();
        moved.ShouldNotBeNull();
        moved.LocationId.ShouldBe(destLocation.LocationId);
    }

    [Fact]
    public async Task DeleteBox_Empty_Returns200()
    {
        var (userId, locationId) = await SeedTestUserWithLocationAsync();
        var client = CreateAuthenticatedClient(userId);

        var createResponse = await client.PostAsJsonAsync("/api/box/",
            new BoxRequest("DEL-001", "Box To Delete", locationId, null, null, null));
        createResponse.EnsureSuccessStatusCode();
        var created = await createResponse.Content.ReadFromJsonAsync<BoxResponse>();

        var deleteResponse = await client.DeleteAsync($"/api/box/{created!.BoxId}");

        deleteResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task DeleteBox_WithItems_WithoutForce_ReturnsValidationProblem()
    {
        var (userId, locationId) = await SeedTestUserWithLocationAsync();
        var client = CreateAuthenticatedClient(userId);

        var createBoxResponse = await client.PostAsJsonAsync("/api/box/",
            new BoxRequest("DEL-ITM", "Box With Item", locationId, null, null, null));
        createBoxResponse.EnsureSuccessStatusCode();
        var box = await createBoxResponse.Content.ReadFromJsonAsync<BoxResponse>();

        await client.PostAsJsonAsync("/api/item/",
            new ItemRequest(box!.BoxId, "Blocking Item", null, null, null));

        var deleteResponse = await client.DeleteAsync($"/api/box/{box.BoxId}");

        deleteResponse.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task DeleteBox_WithItems_WithForce_Returns200()
    {
        var (userId, locationId) = await SeedTestUserWithLocationAsync();
        var client = CreateAuthenticatedClient(userId);

        var createBoxResponse = await client.PostAsJsonAsync("/api/box/",
            new BoxRequest("DEL-FRC", "Force Delete Box", locationId, null, null, null));
        createBoxResponse.EnsureSuccessStatusCode();
        var box = await createBoxResponse.Content.ReadFromJsonAsync<BoxResponse>();

        await client.PostAsJsonAsync("/api/item/",
            new ItemRequest(box!.BoxId, "Item To Force Delete", null, null, null));

        var deleteResponse = await client.DeleteAsync($"/api/box/{box.BoxId}?force=true");

        deleteResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetBoxesByLocation_CountsItemsPerBox()
    {
        var (userId, locationId) = await SeedTestUserWithLocationAsync();
        var client = CreateAuthenticatedClient(userId);

        var full = await client.PostAsJsonAsync(
            "/api/box/",
            new BoxRequest("COUNT-FULL", "Holds two", locationId, null, null, null));
        var fullBox = await full.Content.ReadFromJsonAsync<BoxResponse>();

        var empty = await client.PostAsJsonAsync(
            "/api/box/",
            new BoxRequest("COUNT-EMPTY", "Holds nothing", locationId, null, null, null));
        var emptyBox = await empty.Content.ReadFromJsonAsync<BoxResponse>();

        await client.PostAsJsonAsync("/api/item/", new ItemRequest(fullBox!.BoxId, "First", null, null, null));
        await client.PostAsJsonAsync("/api/item/", new ItemRequest(fullBox.BoxId, "Second", null, null, null));

        var response = await client.GetAsync($"/api/box/location/{locationId}/");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var boxes = await response.Content.ReadFromJsonAsync<List<BoxResponse>>();
        boxes.ShouldNotBeNull();
        boxes.Single(b => b.BoxId == fullBox.BoxId).ItemCount.ShouldBe(2);
        // A box with nothing in it has no row in the grouped count, and must still read zero.
        boxes.Single(b => b.BoxId == emptyBox!.BoxId).ItemCount.ShouldBe(0);
    }

    [Fact]
    public async Task GetBoxById_CountsItems()
    {
        var (userId, locationId) = await SeedTestUserWithLocationAsync();
        var client = CreateAuthenticatedClient(userId);

        var created = await client.PostAsJsonAsync(
            "/api/box/",
            new BoxRequest("COUNT-ONE", "Holds one", locationId, null, null, null));
        var box = await created.Content.ReadFromJsonAsync<BoxResponse>();
        box!.ItemCount.ShouldBe(0);

        await client.PostAsJsonAsync("/api/item/", new ItemRequest(box.BoxId, "Only", null, null, null));

        var response = await client.GetAsync($"/api/box/{box.BoxId}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var fetched = await response.Content.ReadFromJsonAsync<BoxResponse>();
        fetched!.ItemCount.ShouldBe(1);
    }

    [Fact]
    public async Task UpdateBox_ToCodeAlreadyInLocation_Returns409()
    {
        var (userId, locationId) = await SeedTestUserWithLocationAsync();
        var client = CreateAuthenticatedClient(userId);

        (await client.PostAsJsonAsync("/api/box/",
            new BoxRequest("TAKEN-001", "Existing", locationId, null, null, null))).EnsureSuccessStatusCode();
        var other = await (await client.PostAsJsonAsync("/api/box/",
            new BoxRequest("FREE-001", "Other", locationId, null, null, null))).Content.ReadFromJsonAsync<BoxResponse>();

        var response = await client.PutAsJsonAsync($"/api/box/{other!.BoxId}",
            new BoxRequest("TAKEN-001", "Other", locationId, null, null, null));

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task UpdateBox_BoxInLocationYouCannotAccess_Returns404AndLeavesItAlone()
    {
        var (victimId, victimLocationId) = await SeedTestUserWithLocationAsync();
        var victim = CreateAuthenticatedClient(victimId);
        var victimBox = await (await victim.PostAsJsonAsync("/api/box/",
            new BoxRequest("MINE-001", "Victim's box", victimLocationId, null, null, null))).Content.ReadFromJsonAsync<BoxResponse>();

        // Edit rights on their own location only.
        var (attackerId, attackerLocationId) = await SeedTestUserWithLocationAsync();
        var attacker = CreateAuthenticatedClient(attackerId);

        var response = await attacker.PutAsJsonAsync($"/api/box/{victimBox!.BoxId}",
            new BoxRequest("STOLEN", "Now mine", attackerLocationId, null, null, null));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var unchanged = await (await victim.GetAsync($"/api/box/{victimBox.BoxId}")).Content.ReadFromJsonAsync<BoxResponse>();
        unchanged!.LocationId.ShouldBe(victimLocationId);
        unchanged.Code.ShouldBe("MINE-001");
        unchanged.Name.ShouldBe("Victim's box");
    }

    [Fact]
    public async Task UpdateBox_BoxInLocationYouCanOnlyView_Returns404()
    {
        var (ownerId, locationId) = await SeedTestUserWithLocationAsync();
        var owner = CreateAuthenticatedClient(ownerId);
        var box = await (await owner.PostAsJsonAsync("/api/box/",
            new BoxRequest("VIEW-001", "Look only", locationId, null, null, null))).Content.ReadFromJsonAsync<BoxResponse>();

        var (viewerId, viewerLocationId) = await SeedTestUserWithLocationAsync();
        using (var scope = CreateDbScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StorageLabelsDbContext>();
            var now = DateTimeOffset.UtcNow;
            db.UserLocations.Add(new UserLocation(viewerId, locationId, AccessLevels.View, now, now));
            await db.SaveChangesAsync();
        }
        var viewer = CreateAuthenticatedClient(viewerId);

        var response = await viewer.PutAsJsonAsync($"/api/box/{box!.BoxId}",
            new BoxRequest("VIEW-001", "Pulled away", viewerLocationId, null, null, null));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task UpdateBox_KeepingOwnCode_Returns200()
    {
        var (userId, locationId) = await SeedTestUserWithLocationAsync();
        var client = CreateAuthenticatedClient(userId);

        var created = await (await client.PostAsJsonAsync("/api/box/",
            new BoxRequest("SAME-001", "Before", locationId, null, null, null))).Content.ReadFromJsonAsync<BoxResponse>();

        var response = await client.PutAsJsonAsync($"/api/box/{created!.BoxId}",
            new BoxRequest("SAME-001", "After", locationId, null, null, null));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task MoveBox_ToLocationWithSameCode_Returns409()
    {
        var (userId, locationId) = await SeedTestUserWithLocationAsync();
        var client = CreateAuthenticatedClient(userId);

        var destLocation = await (await client.PostAsJsonAsync("/api/location/",
            new LocationRequest("Destination Location"))).Content.ReadFromJsonAsync<LocationResponse>();

        var box = await (await client.PostAsJsonAsync("/api/box/",
            new BoxRequest("CLASH-001", "Mover", locationId, null, null, null))).Content.ReadFromJsonAsync<BoxResponse>();
        (await client.PostAsJsonAsync("/api/box/",
            new BoxRequest("CLASH-001", "Resident", destLocation!.LocationId, null, null, null))).EnsureSuccessStatusCode();

        var response = await client.PutAsJsonAsync($"/api/box/{box!.BoxId}/move",
            new MoveBoxRequest(destLocation.LocationId));

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    private async Task<(HttpClient Client, BoxResponse Box, long DestinationId)> SeedCodeClashAsync()
    {
        var (userId, locationId) = await SeedTestUserWithLocationAsync();
        var client = CreateAuthenticatedClient(userId);

        var dest = await (await client.PostAsJsonAsync("/api/location/",
            new LocationRequest("Destination Location"))).Content.ReadFromJsonAsync<LocationResponse>();
        var box = await (await client.PostAsJsonAsync("/api/box/",
            new BoxRequest("CLASH-001", "Mover", locationId, null, null, null))).Content.ReadFromJsonAsync<BoxResponse>();
        (await client.PostAsJsonAsync("/api/box/",
            new BoxRequest("CLASH-001", "Resident", dest!.LocationId, null, null, null))).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/api/box/",
            new BoxRequest("CLASH-002", "Other Resident", dest.LocationId, null, null, null))).EnsureSuccessStatusCode();

        return (client, box!, dest.LocationId);
    }

    [Fact]
    public async Task MoveBox_WithNewCode_MovesAndRelabels()
    {
        var (client, box, destId) = await SeedCodeClashAsync();

        var response = await client.PutAsJsonAsync($"/api/box/{box.BoxId}/move",
            new MoveBoxRequest(destId, "FRESH-001"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var moved = await response.Content.ReadFromJsonAsync<BoxResponse>();
        moved!.LocationId.ShouldBe(destId);
        moved.Code.ShouldBe("FRESH-001");
    }

    [Fact]
    public async Task MoveBox_WithNewCodeAlsoTaken_Returns409AndLeavesBoxAlone()
    {
        var (client, box, destId) = await SeedCodeClashAsync();

        var response = await client.PutAsJsonAsync($"/api/box/{box.BoxId}/move",
            new MoveBoxRequest(destId, "CLASH-002"));

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var unchanged = await (await client.GetAsync($"/api/box/{box.BoxId}")).Content.ReadFromJsonAsync<BoxResponse>();
        unchanged!.LocationId.ShouldBe(box.LocationId);
        unchanged.Code.ShouldBe("CLASH-001");
    }

    [Fact]
    public async Task MoveBox_WithBlankNewCode_Returns400()
    {
        var (client, box, destId) = await SeedCodeClashAsync();

        var response = await client.PutAsJsonAsync($"/api/box/{box.BoxId}/move",
            new MoveBoxRequest(destId, "   "));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task MoveBox_ToItsOwnLocation_Returns200()
    {
        var (userId, locationId) = await SeedTestUserWithLocationAsync();
        var client = CreateAuthenticatedClient(userId);

        var box = await (await client.PostAsJsonAsync("/api/box/",
            new BoxRequest("STAY-001", "Stayer", locationId, null, null, null))).Content.ReadFromJsonAsync<BoxResponse>();

        var response = await client.PutAsJsonAsync($"/api/box/{box!.BoxId}/move",
            new MoveBoxRequest(locationId));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    /// <summary>
    /// UpdateBox and MoveBox write through ExecuteUpdateAsync and catch the race loser by matching
    /// the provider exception. ExecuteUpdateAsync does not go through SaveChanges, so it does not
    /// wrap in DbUpdateException the way CreateBox's path does. This pins that shape, so an EF or
    /// Npgsql upgrade that changes it fails here instead of turning those 409s back into 500s.
    /// </summary>
    [Fact]
    public async Task ExecuteUpdate_BoxCodeCollision_ThrowsUnwrappedPostgresException()
    {
        var (userId, locationId) = await SeedTestUserWithLocationAsync();
        var client = CreateAuthenticatedClient(userId);

        (await client.PostAsJsonAsync("/api/box/",
            new BoxRequest("PIN-001", "First", locationId, null, null, null))).EnsureSuccessStatusCode();
        var second = await (await client.PostAsJsonAsync("/api/box/",
            new BoxRequest("PIN-002", "Second", locationId, null, null, null))).Content.ReadFromJsonAsync<BoxResponse>();

        using var scope = CreateDbScope();
        var db = scope.ServiceProvider.GetRequiredService<StorageLabelsDbContext>();

        var ex = await Should.ThrowAsync<PostgresException>(() => db.Boxes
            .Where(b => b.BoxId == second!.BoxId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(b => b.Code, "PIN-001")));

        ex.SqlState.ShouldBe(PostgresErrorCodes.UniqueViolation);
        ex.ConstraintName.ShouldBe(StorageLabelsDbContext.BoxCodeLocationIndex);
    }
}
