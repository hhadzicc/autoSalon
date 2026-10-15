using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Autosalon_OneZone.Data;
using Autosalon_OneZone.Models;
using Autosalon_OneZone.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutosalonOneZone.Tests;

public class SupportAccessTests : IClassFixture<AutosalonFactory>, IDisposable
{
    private readonly WebApplicationFactory<Autosalon_OneZone.Controllers.HomeController> _app;

    public SupportAccessTests(AutosalonFactory factory)
    {
        _app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = "SupportAccessTest";
                options.DefaultChallengeScheme = "SupportAccessTest";
                options.DefaultForbidScheme = "SupportAccessTest";
            }).AddScheme<AuthenticationSchemeOptions, SupportAccessAuthentication>("SupportAccessTest", _ => { })));
    }

    [Theory]
    [InlineData("Administrator")]
    [InlineData("Prodavac")]
    [InlineData("Administrator,Kupac")]
    [InlineData("Prodavac,Kupac")]
    public async Task Staff_cannot_use_customer_support_even_with_buyer_role(string roles)
    {
        using var client = CreateClient(roles);
        using var scope = _app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var initialCount = await db.PodrskaUpiti.CountAsync();

        foreach (var path in new[] { "/Home/Kontakt", "/Profil/Podrska", "/Profil/PodrskaDetalji/1" })
        {
            var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
        foreach (var path in new[] { "/Home/Kontakt", "/Profil/PosaljiPorukuPodrske/1", "/Profil/PonovoOtvoriPodrsku/1" })
        {
            var response = await client.PostAsync(path, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Naslov"] = "Blocked staff inquiry", ["Sadrzaj"] = "Staff must not submit this.", ["Message"] = "Blocked reply"
            }));
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        Assert.Equal(initialCount, await db.PodrskaUpiti.CountAsync());
        var home = await client.GetStringAsync("/");
        Assert.Contains("support-action-disabled", home);
        Assert.Contains("id=\"support-customer-only\"", home);
        Assert.DoesNotContain("href=\"/Home/Kontakt\"", home);
        Assert.DoesNotContain("href=\"/Profil/Podrska", home);
        var profile = await client.GetStringAsync("/Profil");
        Assert.DoesNotContain("href=\"/Profil/Podrska", profile);
    }

    [Fact]
    public async Task Buyer_can_create_read_and_reply_to_their_inquiry()
    {
        using var client = CreateClient("Kupac");
        var contact = await client.GetStringAsync("/Home/Kontakt");
        var token = Regex.Match(contact, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(token);
        var response = await client.PostAsync("/Home/Kontakt", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = WebUtility.HtmlDecode(token),
            ["Naslov"] = "Buyer inquiry", ["Sadrzaj"] = "Please help me choose a vehicle."
        }));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        Assert.StartsWith("/Profil/PodrskaDetalji/", location);
        Assert.Contains("Buyer inquiry", await client.GetStringAsync(location));
        Assert.Contains("href=\"/Profil/Podrska\"", await client.GetStringAsync("/Profil"));
        var id = location.Split('/').Last();
        response = await client.PostAsync("/Profil/PosaljiPorukuPodrske/" + id, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = WebUtility.HtmlDecode(token), ["Message"] = "Can you provide more information?"
        }));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("Can you provide more information?", await client.GetStringAsync(location));
    }

    private HttpClient CreateClient(string roles)
    {
        var client = _app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var scope = _app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Users.Add(new ApplicationUser
        {
            Id = "support-access-user", UserName = "support-test", Email = "support-test@example.com", Ime = "Support", Prezime = "Test"
        });
        db.SaveChanges();
        client.DefaultRequestHeaders.Add("X-Test-Roles", roles);
        return client;
    }

    public void Dispose() => _app.Dispose();
}

public sealed class SupportAccessAuthentication : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public SupportAccessAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : base(options, logger, encoder) { }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, "support-access-user"), new(ClaimTypes.Name, "support-test")
        };
        claims.AddRange(Request.Headers["X-Test-Roles"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(role => new Claim(ClaimTypes.Role, role)));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, IdentityConstants.ApplicationScheme));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
    }
}
