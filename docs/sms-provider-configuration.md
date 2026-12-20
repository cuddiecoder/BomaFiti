# BomaFiti SMS provider setup

Each landlord configures an independent SMS account from **Company settings > Billing & notices > SMS provider**. Only that landlord's Owner and an authorized BomaFiti administrator can edit it. The account is used for bulk SMS, invoices, receipts, reminders, and water bills. The platform owner's Advanta reseller account is separate and is never used as a landlord's send account.

## Advanta

Advanta is the default built-in provider. Enter the exact API domain Advanta issued when registering the account, along with that account's Partner ID, sender ID, and API key. Every account stores its own domain and credentials, including accounts registered on different Advanta domains. For an Advanta reseller child account, select **Advanta reseller child account**; the Partner ID sent to Advanta is prefixed with `BMF` (for example, `14248` becomes `BMF14248`). Direct and parent accounts send the Partner ID as issued. Saving settings checks `POST /api/services/getbalance`; it does not send an SMS. A successful check confirms the credentials and reports provider credit.

BomaFiti's platform owner has a separate Advanta reseller account in **Super Admin > Platform Settings**. It is used for platform balance and reseller credit operations. Landlord sends use only the URL and credentials saved on that landlord's account.

## Custom HTTP/JSON provider

Choose **Custom HTTP/JSON gateway** for a different SMS provider. Configure its Base URL, send and balance paths and methods, optional authentication, request headers, query parameters, JSON body templates, and the response field containing its numeric balance. Custom authentication and header values are encrypted with ASP.NET Data Protection before they are stored. Selecting another provider clears credentials belonging to the provider being replaced.

JSON templates support these tokens:

- `{{message}}`: one message as a JSON string.
- `{{recipient}}`: comma-separated recipients as a JSON string.
- `{{recipients}}`: recipients as a JSON array.
- `{{messages}}`: personalized messages as an array of objects with `recipient`, `message`, and `clientSmsId` fields.
- `{{senderId}}`, `{{footer}}`, `{{scheduledFor}}`, and `{{apiKey}}`.

For GET methods, configure parameters as a JSON object; token values become URL query values. POST, PUT, and PATCH requests send the configured JSON body. The balance response path accepts dot notation and array indexes, such as `data.credit` or `accounts[0].balance`.

The custom adapter treats a 2xx send response as accepted unless a success JSON path and expected value are configured. It treats every submitted recipient as accepted together; vendor-specific partial recipient results need a provider-specific adapter. Custom delivery-report polling is not available in this generic adapter, so message acceptance should not be treated as final handset delivery.

Use the save and connection check after setup. It requests a balance only and does not send an SMS. A provider may need different response paths, headers, or payload templates; follow that provider's API documentation when configuring the fields.

## Advanta API routes used

The built-in adapter uses JSON POST requests to `sendsms`, `sendbulk`, `getbalance`, and `getdlr` under `/api/services/`. A normal send can include up to 1,000 comma-separated mobile numbers. Personalized messages use `sendbulk`, with `count` and one `smslist` entry per recipient. Partner ID, API key, and sender ID are repeated consistently in each entry. Provider response codes and message IDs are recorded per recipient.

## Deployment

Apply pending BomaFiti migrations against the target database before launching a release. For real provider traffic, set `Advanta__UseSandbox=false` in the host environment. When sandbox mode is enabled, sends are simulated and no provider request is made.
