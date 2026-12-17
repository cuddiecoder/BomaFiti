# SMS provider configuration

Boma Fiti keeps two Advanta configurations separate:

- Each landlord company saves its own Advanta gateway URL, Partner ID, API key, sender ID, and enabled state in its company SMS account. Company bulk sends, balance checks, invoice notices, receipts, and water-bill notices use those company values.
- Boma Fiti's platform owner saves the platform reseller gateway URL and reseller credentials in **Super Admin > Platform Settings**. Those values are used for platform-level balance checks and reseller credit operations.

Changing the platform owner's gateway URL does not change a landlord company's SMS route. New or existing landlord accounts must have their own gateway URL and credentials configured in **Boma Fiti â†’ Billing Settings â†’ SMS gateway settings**.

Advanta is the SMS provider currently implemented by Boma Fiti. The account model keeps the gateway URL per company so companies can use different Advanta gateway hosts. Adding another SMS vendor requires an integration for that vendor's API and credential format; changing the URL alone does not change vendors.

The gateway URL must be an absolute `http://` or `https://` URL. API keys are entered as secrets and are never redisplayed by the settings form.
