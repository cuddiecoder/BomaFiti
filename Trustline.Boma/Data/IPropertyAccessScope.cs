namespace Trustline.Boma.Data;

/// <summary>Per-request property IDs used by Boma's global data filters.</summary>
public interface IPropertyAccessScope
{
    bool IsRestricted { get; }
    int[] PropertyIds { get; }
}
