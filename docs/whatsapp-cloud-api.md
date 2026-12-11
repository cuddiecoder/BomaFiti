# WhatsApp Cloud API setup

BomaFiti sends tenant invoices, water bills, and payment receipts through Meta's WhatsApp Cloud API. Each landlord company stores its own Phone Number ID, encrypted access token, template names, and channel switches under Boma > Billing Settings.

## Meta setup

1. Create or use the Meta Business portfolio and WhatsApp Business Account (WABA), then add and verify the business phone number.
2. Create a Meta developer app with the WhatsApp product and grant the token `whatsapp_business_messaging` permission. Use a system-user token for the server instead of a short-lived test token.
3. In WhatsApp Manager, create and wait for approval of three Utility templates. Each must use positional body parameters in this order:
   - Invoice: tenant name, invoice number, house/unit number, balance due, due date.
   - Receipt: tenant name, receipt number, amount received, payment date, balance after payment.
   - Water bill: tenant name, usage month, house/unit number, current water charge, total water balance due.
4. Record the Cloud API Phone Number ID, exact approved template names, token, and template language code. BomaFiti normalizes Kenyan numbers to `254...` before sending.
5. Tenants must have a valid WhatsApp number and have agreed to receive these messages. A successful API response means Meta accepted the message; it does not confirm delivery. Delivery webhooks are not included in this outbound integration.

Meta sends template messages through the phone-number `/messages` endpoint, and templates are created and managed against the WABA. See [Meta's WhatsApp Cloud API overview](https://developers.facebook.com/documentation/business-messaging/whatsapp/overview/) and [message template reference](https://developers.facebook.com/docs/graph-api/reference/whats-app-business-account/message_templates/).

## Application configuration

Enter the company's credentials in Boma > Billing Settings. The access token is encrypted with ASP.NET Data Protection before it is saved. ASP.NET Data Protection keys must persist across restarts and production servers. The optional `WhatsApp` configuration section remains a platform fallback for company settings that have not been entered yet; keep its token in User Secrets locally or the production secret store, never in tracked `appsettings.json`.

```text
WhatsApp:AccessToken
WhatsApp:PhoneNumberId
WhatsApp:GraphApiVersion       (fallback defaults to v27.0)
WhatsApp:InvoiceTemplateName
WhatsApp:ReceiptTemplateName
WhatsApp:WaterBillTemplateName
WhatsApp:LanguageCode          (fallback defaults to en)
```

The app does not need the WABA ID to send messages because the send endpoint uses the Phone Number ID. The WABA ID is used in Meta Manager/API operations for templates and account administration.
