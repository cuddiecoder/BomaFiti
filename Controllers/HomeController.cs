using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using BomaFiti.Models;
using BomaFiti.Services;
using System.Net;

namespace BomaFiti.Controllers;

public class HomeController : Controller
{
    private readonly IEmailSender _emailSender;

    public HomeController(IEmailSender emailSender) => _emailSender = emailSender;

    public IActionResult Index()
    {
        return View();
    }

    [HttpGet("/property-management-software")]
    public IActionResult PropertyManagement() => Product("portfolio");

    [HttpGet("/rental-billing")]
    public IActionResult RentalBilling() => Product("billing");

    [HttpGet("/water-billing")]
    public IActionResult WaterBilling() => Product("water");

    [HttpGet("/property-operations")]
    public IActionResult PropertyOperations() => Product("operations");

    private IActionResult Product(string key)
    {
        var page = PublicProductPageViewModel.Pages[key];
        ViewData["Title"] = page.Title;
        ViewData["Description"] = page.Description;
        ViewData["CanonicalPath"] = page.Path;
        return View("Product", page);
    }

    [Route("/privacy")]
    [Route("/privacy-policy")]
    public IActionResult Privacy()
    {
        ViewData["CanonicalPath"] = "/privacy";
        return View();
    }

    [HttpGet("/contact")]
    public IActionResult Contact(string? intent = null) => View(new WebsiteContactViewModel
    {
        InquiryType = string.Equals(intent, "demo", StringComparison.OrdinalIgnoreCase) ? "demo" : "general"
    });

    [HttpPost("/contact")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Contact(WebsiteContactViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var inquiryTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["demo"] = "Book a product demo",
            ["general"] = "General enquiry",
            ["support"] = "Product support",
            ["partnership"] = "Partnership enquiry"
        };
        if (!inquiryTypes.TryGetValue(model.InquiryType, out var inquiryLabel))
        {
            ModelState.AddModelError(nameof(model.InquiryType), "Choose a valid enquiry type.");
            return View(model);
        }

        var safeName = WebUtility.HtmlEncode(model.Name.Trim());
        var safeEmail = WebUtility.HtmlEncode(model.Email.Trim());
        var safeCompany = WebUtility.HtmlEncode(model.Company?.Trim() ?? "Not provided");
        var safePhone = WebUtility.HtmlEncode(model.Phone?.Trim() ?? "Not provided");
        var safePortfolio = WebUtility.HtmlEncode(model.PortfolioSize?.Trim() ?? "Not provided");
        var safeMessage = WebUtility.HtmlEncode(model.Message.Trim()).Replace("\r\n", "<br>").Replace("\n", "<br>");
        var plainText = $"Enquiry: {inquiryLabel}\nName: {model.Name.Trim()}\nEmail: {model.Email.Trim()}\nCompany: {model.Company?.Trim()}\nPhone: {model.Phone?.Trim()}\nPortfolio size: {model.PortfolioSize?.Trim()}\n\n{model.Message.Trim()}";
        model.Submitted = await _emailSender.SendAsync(
            "info@trustlinecyber.co.ke", "Trustline Cyber & Cloud Group",
            $"Boma Fiti - {inquiryLabel}",
            $"<p><strong>Enquiry:</strong> {WebUtility.HtmlEncode(inquiryLabel)}<br><strong>Name:</strong> {safeName}<br><strong>Email:</strong> {safeEmail}<br><strong>Company:</strong> {safeCompany}<br><strong>Phone:</strong> {safePhone}<br><strong>Portfolio size:</strong> {safePortfolio}</p><p>{safeMessage}</p>",
            plainText);
        return View(model);
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
