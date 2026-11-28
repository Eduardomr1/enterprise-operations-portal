using OpsCore.Application.DTOs;

namespace OpsCore.Web.Services;

public sealed class AuthSessionState
{
    public string? AccessToken { get; private set; }
    public DateTime? AccessTokenExpiresAtUtc { get; private set; }
    public string? RefreshToken { get; private set; }
    public UserProfileDto? CurrentUser { get; private set; }

    public bool IsAuthenticated => !string.IsNullOrWhiteSpace(AccessToken) && CurrentUser is not null;

    public bool CanApproveOrders => CurrentUser?.Role is "Admin" or "OperationsManager";
    public bool CanManageFinance => CurrentUser?.Role is "Admin" or "FinancialAnalyst";
    public bool CanManageWebhooks => CurrentUser?.Role is "Admin" or "OperationsManager";

    public event Action? OnChange;

    public void SetSession(AuthResponse response)
    {
        AccessToken = response.AccessToken;
        AccessTokenExpiresAtUtc = response.AccessTokenExpiresAtUtc;
        RefreshToken = response.RefreshToken;
        CurrentUser = response.User;
        OnChange?.Invoke();
    }

    public void Clear()
    {
        AccessToken = null;
        AccessTokenExpiresAtUtc = null;
        RefreshToken = null;
        CurrentUser = null;
        OnChange?.Invoke();
    }
}
