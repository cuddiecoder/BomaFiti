using BomaFiti.Models;

namespace BomaFiti.Services.Sms;

public static class SmsGatewayAccountCredentials
{
    public static AdvantaCredentials Create(SmsAccount account, CustomSmsGatewaySettingsProtector protector) =>
        new(account.AdvantaApiKey ?? string.Empty, account.AdvantaPartnerId ?? string.Empty,
            account.AdvantaBaseUrl, account.SmsProvider,
            protector.Unprotect(account.CustomSmsGatewaySettingsProtected));
}
