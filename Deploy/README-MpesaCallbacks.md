# Daraja callback setup

Set `Mpesa__CallbackSecret` to a random value of at least 32 characters and keep it in the server's secret store. Do not commit the live value. The same value protects STK and C2B callbacks.

Set `Mpesa__CallbackBaseUrl` to `https://boma.trustlinecyber.co.ke`. STK callback URLs are built as:

```text
https://<host>/api/mpesa/<secret>/callback
```

Register these C2B URLs with Daraja:

```text
https://<host>/api/mpesa/c2b/<secret>/validate
https://<host>/api/mpesa/c2b/<secret>/confirm
```

Callbacks are rejected until the secret is configured. Restrict access to IIS and proxy logs because the callback token appears in the request path. Rotate the token and update the registered C2B URLs if it is exposed.

## First deployment

Set `SuperAdminSeed__Email` and `SuperAdminSeed__Password` in the deployment secret store before the first start. Boma Fiti will stop startup if it needs to create the first platform owner and these secrets are missing. Set the Trustline marketing site's `BomaSiteUrl` to this public HTTPS address.
