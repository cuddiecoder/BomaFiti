# BomaFiti

BomaFiti is a standalone property management SaaS platform for landlords and property managers in Kenya. The BomaFiti platform owner onboards landlord companies; each company manages its own properties, staff, tenants, leases, billing and communications.

This repository contains the application and the source libraries it needs to build. It does not contain the TrustlineApp web project. The public Trustline website can link to the standalone BomaFiti site.

## Requirements

- .NET SDK 10.0
- Docker Desktop with the PostgreSQL container used for local development running
- PostgreSQL database `bomafiti_dev` and login role `bomafiti_app`

The local database and role are separate from the Trustline application database. Create or reset the role password interactively in PostgreSQL; do not commit credentials:

```powershell
docker exec -it trustline-postgres psql -U trustline_app -d trustline_db
```

At the `psql` prompt:

```sql
ALTER ROLE bomafiti_app LOGIN;
\password bomafiti_app
\q
```

## Local configuration

Run these commands from the repository root. Enter the password you set for `bomafiti_app` and a private platform-owner password. These values are stored in the .NET user-secrets store, not in Git:

```powershell
$dbSecure = Read-Host "BomaFiti database password" -AsSecureString
$dbPassword = [System.Net.NetworkCredential]::new("", $dbSecure).Password
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=bomafiti_dev;Username=bomafiti_app;Password=$dbPassword" --project BomaFiti.csproj
Remove-Variable dbPassword, dbSecure

$ownerSecure = Read-Host "BomaFiti platform owner password" -AsSecureString
$ownerPassword = [System.Net.NetworkCredential]::new("", $ownerSecure).Password
dotnet user-secrets set "SuperAdminSeed:Email" "owner@bomafiti.co.ke" --project BomaFiti.csproj
dotnet user-secrets set "SuperAdminSeed:Password" $ownerPassword --project BomaFiti.csproj
Remove-Variable ownerPassword, ownerSecure
```

The first platform owner signs in at `/account/login` with the configured email and password. The owner can create landlord companies, set or reset their initial passwords, view platform activity, and configure each company's subscription billing mode and billing cycle.

## Build and run

```powershell
dotnet tool update --global dotnet-ef --version 10.0.16
dotnet restore BomaFiti.slnx
dotnet build BomaFiti.csproj -c Preview
dotnet ef database update --context BomaPlatformDbContext --project . --startup-project . --configuration Preview
dotnet ef database update --context BomaDbContext --project . --startup-project . --configuration Preview
dotnet run --project BomaFiti.csproj --launch-profile http
```

Open `http://localhost:5188`. The `http` launch profile pins the local HTTP port to 5188. The HTTPS profile uses HTTP port 5188 and HTTPS port 7018.

Apply both database migrations against each target environment before launching a release, including production. For real SMS delivery, set `Advanta__UseSandbox=false` in the host environment; when it is true, sends are simulated and no provider request is made.

## Company communications setup

Communication provider details belong to each landlord company.

- **SMS:** Open **Company settings > SMS provider**. Advanta is the built-in default; a company can instead configure a custom HTTP/JSON gateway using that provider's endpoints, headers, request templates, and balance response field. The same company SMS account is used for bulk SMS, invoices, receipts, reminders, and water bills. Use the balance connection check before sending.
- **Email:** Configure the platform SMTP sender in the deployment's secret configuration. Company billing settings choose which invoice, receipt and water-bill email notices are enabled.
- **WhatsApp:** In the company's Boma Billing Settings, configure its WhatsApp Cloud API access token, Phone Number ID, approved invoice/receipt/water-bill template names, and language. Set the template channel toggles there as well. The access token is stored protected in the database. WhatsApp template messages require approved templates and a valid recipient opt-in.

Water readings are recorded and billed by usage month. Water bills can be sent by SMS, email, or WhatsApp before being included in the following rent invoice. The rent invoice shows the water charge and allocations already paid. Payments can be allocated to water, rent and other charges, or all outstanding bills. Reading history supports month selection, search, monthly totals, and editing readings where needed.

## Production configuration

Use a separate production database (suggested name `bomafiti_prod`) and application role `bomafiti_prod_app`. Store `ConnectionStrings__DefaultConnection`, initial owner seed credentials, SMTP, SMS, M-Pesa, and site URL settings in IIS environment variables or a secret manager. Do not place secrets in `appsettings.json`, source control, or deployment logs. Persist ASP.NET Core Data Protection keys across restarts and deployments so protected company credentials and authentication cookies remain usable.

Production deployment and domain cutover are not part of the local setup. Review the deployment settings and run the local workflows before publishing to IIS.

Property images are stored outside the public web root under `App_Data/property-images` and served only through company-authorized application routes. Production hosts must grant the app write access to this directory, persist it across releases, and include it in backups. A multi-instance deployment should move this storage behind a shared object-storage service before serving uploads from multiple nodes.

## License

See [LICENSE](LICENSE).
