using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace BomaFiti.Models;

public sealed class SmsProviderSettingsViewModel
{
    [Required]
    public string Provider { get; set; } = "Advanta";

    [Required, MaxLength(200), Url]
    [Display(Name = "Gateway Base URL")]
    public string BaseUrl { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter this company's approved sender ID before saving SMS settings."), MaxLength(20)]
    public string? SenderId { get; set; }
    [MaxLength(100)] public string? PartnerId { get; set; }
    [MaxLength(500), DataType(DataType.Password)] public string? ApiKey { get; set; }
    public bool HasApiKey { get; set; }
    public bool IsActive { get; set; } = true;
    public int? CompanyId { get; set; }
    public int? SmsAccountId { get; set; }
    public bool IsPlatformAccount { get; set; }
    public decimal? ReportedBalance { get; set; }
    public DateTime? BalanceCheckedAtUtc { get; set; }

    public string SendEndpoint { get; set; } = "/messages/bulk";
    public string SendMethod { get; set; } = "POST";
    public string BalanceEndpoint { get; set; } = "/balance";
    public string BalanceMethod { get; set; } = "POST";
    public string AuthenticationType { get; set; } = "None";
    public string AuthenticationHeaderName { get; set; } = "Authorization";
    [DataType(DataType.Password)] public string? AuthenticationValue { get; set; }
    public bool HasCustomAuthenticationValue { get; set; }
    public bool ClearAuthenticationValue { get; set; }
    public List<CustomSmsHeaderViewModel> Headers { get; set; } = new();
    public string SendParametersJson { get; set; } = "{}";
    public string BalanceParametersJson { get; set; } = "{}";
    public string SendRequestBodyJson { get; set; } = "{\"to\":{{recipient}},\"message\":{{message}},\"from\":{{senderId}}}";
    public string BalanceRequestBodyJson { get; set; } = "{}";
    public string? SendSuccessJsonPath { get; set; }
    public string? SendSuccessValue { get; set; } = "true";
    public string BalanceValueJsonPath { get; set; } = "credit";
    public string? MessageIdJsonPath { get; set; }
    public string? Footer { get; set; }
}

public sealed class CustomSmsHeaderViewModel
{
    public string? Name { get; set; }
    [DataType(DataType.Password)] public string? Value { get; set; }
    public bool IncludeInBalance { get; set; } = true;
    public bool HasSavedValue { get; set; }
    public bool ClearSavedValue { get; set; }
}
