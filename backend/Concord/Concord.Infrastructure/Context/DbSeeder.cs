using Concord.Domain.Entities;
using Concord.Domain.Enums;
using Concord.Domain.Exceptions;
using Concord.Infrastructure.Services;
using Concord.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

namespace Concord.Infrastructure.Context;

public static class DbSeeder
{
    public static async Task SeedAsync(ApplicationDbContext context, string? adminPassword)
    {
        if (await context.Users.AnyAsync())
            return;

        if (string.IsNullOrWhiteSpace(adminPassword))
            throw new MissingSettingException(nameof(SeedSettings.AdminPassword));

        var adminPasswordHash = PasswordHasher.HashPassword(adminPassword);
        var admin = new User("admin@gmail.com", adminPasswordHash, "994773911322", "az-AZ", Roles.Admin, "Admin", "Admin");
        context.Users.Add(admin);

        await context.SaveChangesAsync();
    }
}
