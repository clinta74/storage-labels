using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using StorageLabelsApi.DataLayer.Models;
using StorageLabelsApi.Datalayer.Models;

namespace StorageLabelsApi.Datalayer;

public class StorageLabelsDbContext([NotNull] DbContextOptions options) : IdentityDbContext<ApplicationUser, ApplicationRole, string>(options)
{
    /// <summary>Database name of the unique index enforcing one box code per location.</summary>
    public const string BoxCodeLocationIndex = "IX_boxes_LocationId_Code";

    /// <summary>Database name of the users primary key.</summary>
    public const string UserPrimaryKey = "PK_users";

    /// <summary>Database name of the userlocations composite primary key.</summary>
    public const string UserLocationPrimaryKey = "PK_userlocations";

    public DbSet<Box> Boxes { get; set; } = null!;
    public DbSet<CommonLocation> CommonLocations { get; set; } = null!;
    public DbSet<Item> Items { get; set; } = null!;
    public DbSet<Location> Locations { get; set; } = null!;
    public DbSet<RefreshToken> RefreshTokens { get; set; } = null!;
    
    // Legacy Auth0 users table - hiding base.Users intentionally for backward compatibility
    public new DbSet<User> Users { get; set; } = null!;
    public DbSet<UserLocation> UserLocations { get; set; } = null!;
    public DbSet<ImageMetadata> Images { get; set; } = null!;
    public DbSet<EncryptionKey> EncryptionKeys { get; set; } = null!;
    public DbSet<EncryptionKeyRotation> EncryptionKeyRotations { get; set; } = null!;
    public DbSet<LabelPrintJob> LabelPrintJobs { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Call base to configure Identity tables
        base.OnModelCreating(modelBuilder);

        // Configure Identity table names to use lowercase (PostgreSQL convention)
        modelBuilder.Entity<ApplicationUser>().ToTable("aspnetusers");
        modelBuilder.Entity<ApplicationRole>().ToTable("aspnetroles");
        modelBuilder.Entity<Microsoft.AspNetCore.Identity.IdentityUserRole<string>>().ToTable("aspnetuserroles");
        modelBuilder.Entity<Microsoft.AspNetCore.Identity.IdentityUserClaim<string>>().ToTable("aspnetuserclaims");
        modelBuilder.Entity<Microsoft.AspNetCore.Identity.IdentityUserLogin<string>>().ToTable("aspnetuserlogins");
        modelBuilder.Entity<Microsoft.AspNetCore.Identity.IdentityUserToken<string>>().ToTable("aspnetusertokens");
        modelBuilder.Entity<Microsoft.AspNetCore.Identity.IdentityRoleClaim<string>>().ToTable("aspnetroleclaims");

        // Configure table names to use lowercase (PostgreSQL convention)
        modelBuilder.Entity<Box>().ToTable("boxes");
        modelBuilder.Entity<CommonLocation>().ToTable("commonlocations");
        modelBuilder.Entity<Item>().ToTable("items");
        modelBuilder.Entity<Location>().ToTable("locations");
        modelBuilder.Entity<User>().ToTable("users");
        modelBuilder.Entity<UserLocation>().ToTable("userlocations");
        modelBuilder.Entity<ImageMetadata>().ToTable("images");
        modelBuilder.Entity<RefreshToken>().ToTable("refreshtokens");
        modelBuilder.Entity<EncryptionKey>().ToTable("encryptionkeys");
        modelBuilder.Entity<LabelPrintJob>().ToTable("labelprintjobs");
        modelBuilder.Entity<CommonLocation>().ToTable("commonlocations");
        modelBuilder.Entity<Item>().ToTable("items");
        modelBuilder.Entity<Location>().ToTable("locations");
        modelBuilder.Entity<User>().ToTable("users");
        modelBuilder.Entity<UserLocation>().ToTable("userlocations");
        modelBuilder.Entity<ImageMetadata>().ToTable("images");

        modelBuilder.Entity<Box>()
            .HasKey(box => box.BoxId);

        modelBuilder.Entity<Box>()
            .Property(box => box.ImageMetadataId)
            .HasColumnName("ImageMetadataId");
        
        modelBuilder.Entity<Box>()
            .HasIndex(box => new { box.LocationId, box.Code })
            .HasDatabaseName(BoxCodeLocationIndex)
            .IsUnique();

        modelBuilder.Entity<Box>()
            .HasIndex(box => box.Code);

        modelBuilder.Entity<Box>()
            .HasMany(box => box.Items)
            .WithOne(item => item.Box)
            .HasForeignKey(item => item.BoxId);

        modelBuilder.Entity<CommonLocation>()
            .HasKey(commonLocation => commonLocation.CommonLocationId);

        modelBuilder.Entity<Item>()
            .HasKey(item => item.ItemId);

        modelBuilder.Entity<Item>()
            .Property(item => item.ImageMetadataId)
            .HasColumnName("ImageMetadataId");

        modelBuilder.Entity<Location>()
            .HasKey(location => location.LocationId);

        modelBuilder.Entity<Location>()
            .HasMany(location => location.Boxes)
            .WithOne(box => box.Location)
            .HasForeignKey(box => box.LocationId);

        modelBuilder.Entity<Location>()
            .HasMany(location => location.UserLocations)
            .WithOne(userLocation => userLocation.Location)
            .HasForeignKey(userLocation => userLocation.LocationId);

        modelBuilder.Entity<User>()
            .HasKey(user => user.UserId)
            .HasName(UserPrimaryKey);

        modelBuilder.Entity<User>()
            .HasMany(user => user.UserLocations)
            .WithOne(userLocation => userLocation.User)
            .HasForeignKey(userLocation => userLocation.UserId);

        modelBuilder.Entity<UserLocation>()
            .HasKey(userLocation => new { userLocation.UserId, userLocation.LocationId })
            .HasName(UserLocationPrimaryKey);

        modelBuilder.Entity<ImageMetadata>()
            .HasKey(img => img.ImageId);

        modelBuilder.Entity<ImageMetadata>()
            .HasMany(img => img.ReferencedByBoxes)
            .WithOne(box => box.ImageMetadata)
            .HasForeignKey(box => box.ImageMetadataId);

        modelBuilder.Entity<ImageMetadata>()
            .HasMany(img => img.ReferencedByItems)
            .WithOne(item => item.ImageMetadata)
            .HasForeignKey(item => item.ImageMetadataId);

        modelBuilder.Entity<EncryptionKey>()
            .HasKey(key => key.Kid);

        modelBuilder.Entity<EncryptionKey>()
            .HasIndex(key => new { key.Status, key.Version });

        modelBuilder.Entity<EncryptionKey>()
            .HasMany(key => key.Images)
            .WithOne(img => img.EncryptionKey)
            .HasForeignKey(img => img.EncryptionKeyId)
            .OnDelete(DeleteBehavior.Restrict); // Prevent key deletion if images exist

        modelBuilder.Entity<ImageMetadata>()
            .HasOne(img => img.EncryptionKey)
            .WithMany(key => key.Images)
            .HasForeignKey(img => img.EncryptionKeyId);

        // Configure EncryptionKeyRotation relationships
        modelBuilder.Entity<EncryptionKeyRotation>()
            .HasOne(r => r.FromKey)
            .WithMany()
            .HasForeignKey(r => r.FromKeyId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<EncryptionKeyRotation>()
            .HasOne(r => r.ToKey)
            .WithMany()
            .HasForeignKey(r => r.ToKeyId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<EncryptionKeyRotation>()
            .HasIndex(r => r.Status);

        modelBuilder.Entity<RefreshToken>()
            .HasIndex(token => token.TokenHash)
            .IsUnique();

        modelBuilder.Entity<RefreshToken>()
            .HasIndex(token => token.UserId);

        modelBuilder.Entity<RefreshToken>()
            .HasOne(token => token.User)
            .WithMany()
            .HasForeignKey(token => token.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}