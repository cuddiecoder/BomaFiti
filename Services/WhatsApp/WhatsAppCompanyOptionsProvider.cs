using Microsoft.AspNetCore.DataProtection;
using Trustline.Boma.Models;

namespace BomaFiti.Services.WhatsApp;

public sealed class WhatsAppCompanyOptionsProvider
{
    private readonly IDataProtector _protector;
    private readonly WhatsAppCloudApiOptions _fallback;

    public WhatsAppCompanyOptionsProvider(IDataProtectionProvider protection, Microsoft.Extensions.Options.IOptions<WhatsAppCloudApiOptions> fallback)
    {
        _protector = protection.CreateProtector("BomaFiti.CompanyWhatsAppAccessToken.v1");
        _fallback = fallback.Value;
    }

    public WhatsAppCloudApiOptions Resolve(BomaCompanySettings? company)
    {
        if (company == null) return _fallback;
        string? token = null;
        if (!string.IsNullOrWhiteSpace(company.WhatsAppAccessTokenProtected))
        {
            try { token = _protector.Unprotect(company.WhatsAppAccessTokenProtected); }
            catch (System.Security.Cryptography.CryptographicException) { }
        }
        return new WhatsAppCloudApiOptions
        {
            AccessToken = token ?? _fallback.AccessToken,
            PhoneNumberId = company.WhatsAppPhoneNumberId ?? _fallback.PhoneNumberId,
            GraphApiVersion = string.IsNullOrWhiteSpace(company.WhatsAppGraphApiVersion) ? _fallback.GraphApiVersion : company.WhatsAppGraphApiVersion,
            InvoiceTemplateName = company.WhatsAppInvoiceTemplateName ?? _fallback.InvoiceTemplateName,
            ReceiptTemplateName = company.WhatsAppReceiptTemplateName ?? _fallback.ReceiptTemplateName,
            WaterBillTemplateName = company.WhatsAppWaterBillTemplateName ?? _fallback.WaterBillTemplateName,
            LanguageCode = string.IsNullOrWhiteSpace(company.WhatsAppLanguageCode) ? _fallback.LanguageCode : company.WhatsAppLanguageCode
        };
    }

    public string Protect(string plainText) => _protector.Protect(plainText);
}
