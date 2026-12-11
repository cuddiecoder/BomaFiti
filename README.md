# BomaFiti

BomaFiti is a standalone property management SaaS website and application for `boma.trustlinecyber.co.ke`. The BomaFiti platform owner controls the product and onboards landlord companies. Each landlord company manages its own properties, staff, and renters. The public website, account sign-in, owner portal, and renter portal run in this application with their own Identity store, database, cookie, and Data Protection keys.

## Local database and credentials

The local Docker PostgreSQL database is `bomafiti_dev`; its application role is `bomafiti_app`. The role and database have been created in the existing `trustline-postgres` container. The role intentionally has no password yet. Set one interactively before starting the app:

```powershell
docker exec -it trustline-postgres psql -U trustline_app -d trustline_db
```

At the `psql` prompt, run:

```sql
ALTER ROLE bomafiti_app LOGIN;
\password bomafiti_app
```

Enter and confirm the password when prompted, then `\q`. Do not put the password in this README or a committed file.

Configure the app's local secrets from this directory. Replace the connection string password placeholder with the password you set. Set a private initial password for the BomaFiti platform owner account; this is a separate password from the database password.

```powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=bomafiti_dev;Username=bomafiti_app;Password=YOUR_DATABASE_PASSWORD"
dotnet user-secrets set "SuperAdminSeed:Email" "owner@bomafiti.co.ke"
dotnet user-secrets set "SuperAdminSeed:Password" "YOUR_PLATFORM_OWNER_PASSWORD"
```

## Run locally

From `BomaFiti/`:

```powershell
dotnet tool install --global dotnet-ef --version 10.0.13
dotnet restore BomaFiti.slnx
dotnet ef database update --context BomaPlatformDbContext --project . --startup-project .
dotnet ef database update --context BomaDbContext --project . --startup-project .
dotnet ef database update --context ShopDbContext --project . --startup-project .
dotnet run --project BomaFiti.csproj --launch-profile http
```

The site is at `http://localhost:5188`, with sign-in at `/account/login`. Port 5188 is fixed in the `http` launch profile. The HTTPS profile also uses HTTP port 5188 and HTTPS port 7018.

The three EF contexts use only the BomaFiti database. Their migrations live in this repository; `ShopDbContext` maintains a distinct migration history table. The application seeds roles and the platform owner after Identity migrations have been applied.

## Production database

Use a dedicated production database named `bomafiti_prod` and application role `bomafiti_prod_app`. Do not reuse Trustline's database or credentials. Create the role and database in the production PostgreSQL server, set the role password through the database provider's secure password prompt/secret manager, then configure these application settings in IIS environment variables or the deployment secret store:

- `ConnectionStrings__DefaultConnection` with the production host, database, username, and password.
- `SuperAdminSeed__Email` and `SuperAdminSeed__Password` for the first platform owner only. Remove/rotate the seed password after the first successful initialization.
- SMTP, Advanta SMS, M-Pesa, billing callback, `AppBaseUrl`, and `SiteBaseUrl` settings for production.

Never store production credentials in `appsettings.json` or Git. The production IIS deployment and domain cutover will happen after local verification.

## Communications status

Bulk SMS uses the configured Advanta integration. Email is used for transactional notices such as invitations, invoices, and payment receipts through the configured SMTP sender. Bulk email campaigns and WhatsApp messaging are not implemented yet; WhatsApp needs an agreed provider/API and credentials before it can send real messages.

## Standalone repository

This repository contains the BomaFiti web application and its required Boma, Audit, Shop, and Boma test libraries. These are source projects included here so the solution can build without sibling Trustline projects; it has no reference to the TrustlineApp web project. Trustline's public-site Boma link redirects to this website. The old Boma module remains in TrustlineApp until this standalone app has been verified locally.
