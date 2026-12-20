using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using BomaFiti.Models;

namespace BomaFiti.Data.Seed;

public static class DbSeeder
{
    public const string BomaPlatformCompanySlug = "boma-fiti-platform";

    public static async Task SeedAsync(IServiceProvider services)
    {
        var roles = services.GetRequiredService<RoleManager<IdentityRole>>();
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var db = services.GetRequiredService<BomaPlatformDbContext>();
        var configuration = services.GetRequiredService<IConfiguration>();

        // The BomaFiti database is standalone. Remove optional module flags
        // left behind by the former shared Cyber application so tenants and
        // staff cannot receive them through old assignments or permission rows.
        var retiredModuleKeys = new[] { "communications", "erp", "ids", "cyber-academy" };
        var retiredModules = db.Modules.Where(module => retiredModuleKeys.Contains(module.Key)).ToList();
        if (retiredModules.Count > 0)
        {
            var retiredIds = retiredModules.Select(module => module.Id).ToArray();
            db.UserModuleAccess.RemoveRange(
                db.UserModuleAccess.Where(access => retiredIds.Contains(access.ModuleId)).ToList());
            db.CompanyModules.RemoveRange(
                db.CompanyModules.Where(access => retiredIds.Contains(access.ModuleId)).ToList());
            db.UserPermissions.RemoveRange(
                db.UserPermissions.Where(permission => retiredModuleKeys.Contains(permission.ModuleKey)).ToList());
            db.Modules.RemoveRange(retiredModules);
            await db.SaveChangesAsync();
        }

        var retiredSmsAccountPermissions = db.UserPermissions
            .Where(permission => permission.ModuleKey == "account" && permission.AreaKey == "sms-accounts")
            .ToList();
        if (retiredSmsAccountPermissions.Count > 0)
        {
            db.UserPermissions.RemoveRange(retiredSmsAccountPermissions);
            await db.SaveChangesAsync();
        }

        foreach (var name in new[] { AppRoles.SuperAdmin, AppRoles.PlatformAdmin, AppRoles.Owner, AppRoles.Staff, AppRoles.Tenant })
        {
            if (!await roles.RoleExistsAsync(name))
                await roles.CreateAsync(new IdentityRole(name));
        }

        var bomaModule = db.Modules.SingleOrDefault(module => module.Key == "boma");
        if (bomaModule == null)
        {
            bomaModule = new AppModule
            {
                Key = "boma",
                Name = "Property Management",
                Description = "Property, tenant, lease and rental billing management."
            };
            db.Modules.Add(bomaModule);
        }
        else if (bomaModule.Name != "Property Management")
        {
            bomaModule.Name = "Property Management";
            bomaModule.Description = "Core property, tenant, lease and rental billing features.";
        }
        await db.SaveChangesAsync();

        var platformCompany = db.Companies.SingleOrDefault(c => c.Slug == BomaPlatformCompanySlug);
        if (platformCompany == null)
        {
            platformCompany = new Company
            {
                Name = "Boma Fiti Platform",
                Slug = BomaPlatformCompanySlug,
                IsActive = true
            };
            db.Companies.Add(platformCompany);
            await db.SaveChangesAsync();
        }

        if (!db.CompanyModules.Any(cm => cm.CompanyId == platformCompany.Id && cm.ModuleId == bomaModule.Id))
        {
            db.CompanyModules.Add(new CompanyModule
            {
                CompanyId = platformCompany.Id,
                ModuleId = bomaModule.Id
            });
            await db.SaveChangesAsync();
        }

        if (!(await users.GetUsersInRoleAsync(AppRoles.SuperAdmin)).Any())
        {
            var email = configuration["SuperAdminSeed:Email"]?.Trim();
            var fullName = configuration["SuperAdminSeed:FullName"]?.Trim();
            var password = configuration["SuperAdminSeed:Password"];
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            {
                throw new InvalidOperationException(
                    "Set SuperAdminSeed:Email and SuperAdminSeed:Password before starting Boma Fiti for the first time.");
            }

            if (await users.FindByEmailAsync(email) != null)
            {
                throw new InvalidOperationException(
                    "The configured Boma Fiti platform administrator email already belongs to a non-administrator account.");
            }

            var admin = new ApplicationUser
            {
                UserName = email,
                Email = email,
                FullName = string.IsNullOrWhiteSpace(fullName) ? "Boma Fiti Platform Owner" : fullName,
                EmailConfirmed = true
            };
            var created = await users.CreateAsync(admin, password);
            if (!created.Succeeded)
            {
                throw new InvalidOperationException(
                    "The Boma Fiti platform administrator could not be created. Check the configured password meets the Identity requirements.");
            }

            var assigned = await users.AddToRoleAsync(admin, AppRoles.SuperAdmin);
            if (!assigned.Succeeded)
            {
                await users.DeleteAsync(admin);
                throw new InvalidOperationException("The Boma Fiti platform administrator role could not be assigned.");
            }
        }
    }
}
