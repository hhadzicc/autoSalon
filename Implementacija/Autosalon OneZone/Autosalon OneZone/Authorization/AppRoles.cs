using System.Security.Claims;

namespace Autosalon_OneZone.Authorization;

public static class AppRoles
{
    public const string Administrator = "Administrator";
    public const string Seller = "Prodavac";
    public const string Buyer = "Kupac";
    public const string AdministratorOrSeller = Administrator + "," + Seller;
    public const string CustomerSupportPolicy = "CustomerSupport";

    public static bool IsStaff(ClaimsPrincipal user) =>
        user.IsInRole(Administrator) || user.IsInRole(Seller);

    public static bool CanUseCustomerSupport(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true && user.IsInRole(Buyer) && !IsStaff(user);

    public static readonly IReadOnlyList<string> All =
        new[] { Administrator, Seller, Buyer };
}
