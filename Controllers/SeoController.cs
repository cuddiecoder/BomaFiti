using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BomaFiti.Controllers;

[AllowAnonymous]
public sealed class SeoController(IConfiguration configuration) : Controller
{
    private static readonly (string Path, string Frequency, string Priority)[] PublicPaths =
    [
        ("/", "weekly", "1.0"),
        ("/property-management-software", "monthly", "0.9"),
        ("/rental-billing", "monthly", "0.9"),
        ("/water-billing", "monthly", "0.9"),
        ("/property-operations", "monthly", "0.8"),
        ("/contact", "yearly", "0.6"),
        ("/privacy", "yearly", "0.3")
    ];

    [HttpGet("/robots.txt")]
    public IActionResult Robots()
    {
        var content = $"User-agent: *\nAllow: /\nDisallow: /account/\nDisallow: /Account/\nDisallow: /Boma/\nDisallow: /boma/\nDisallow: /Dashboard/\nDisallow: /dashboard/\nDisallow: /SuperAdmin/\nDisallow: /superadmin/\nDisallow: /tenant/\nDisallow: /Tenant/\nSitemap: {GetSiteBaseUrl()}/sitemap.xml\n";
        return Content(content, "text/plain", Encoding.UTF8);
    }

    [HttpGet("/sitemap.xml")]
    public IActionResult Sitemap()
    {
        XNamespace sitemapNamespace = "http://www.sitemaps.org/schemas/sitemap/0.9";
        var xml = new XDocument(
            new XDeclaration("1.0", "UTF-8", null),
            new XElement(sitemapNamespace + "urlset",
                PublicPaths.Select(page => new XElement(sitemapNamespace + "url",
                    new XElement(sitemapNamespace + "loc", GetSiteBaseUrl() + page.Path),
                    new XElement(sitemapNamespace + "changefreq", page.Frequency),
                    new XElement(sitemapNamespace + "priority", page.Priority)))));

        return Content(xml.ToString(SaveOptions.DisableFormatting), "application/xml", Encoding.UTF8);
    }

    private string GetSiteBaseUrl()
    {
        var configured = configuration["SiteBaseUrl"];
        if (Uri.TryCreate(configured, UriKind.Absolute, out var siteUri)
            && (siteUri.Scheme == Uri.UriSchemeHttp || siteUri.Scheme == Uri.UriSchemeHttps))
        {
            return siteUri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
        }

        return $"{Request.Scheme}://{Request.Host}".TrimEnd('/');
    }
}
