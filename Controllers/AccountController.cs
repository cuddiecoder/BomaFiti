using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Security.Policy;
using System.Threading.Tasks;
using BomaFiti.Data;
using BomaFiti.Models;
using BomaFiti.Services;
using BomaFiti.Services.Sms;

namespace BomaFiti.Controllers
{
    public class AccountController : Controller
    {
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly BomaPlatformDbContext _db;
        private readonly IEmailSender _emailSender;

        public AccountController(
            SignInManager<ApplicationUser> signInManager,
            UserManager<ApplicationUser> userManager,
            BomaPlatformDbContext db,
            IEmailSender emailSender)
        {
            _signInManager = signInManager;
            _userManager = userManager;
            _db = db;
            _emailSender = emailSender;
        }

        [HttpGet]
        public async Task<IActionResult> Login()
        {
            if (Request.Query["companyInactive"] == "true")
                ModelState.AddModelError(string.Empty, "Your company account is currently suspended or unsubscribed. Contact the platform administrator.");
            if (User.Identity?.IsAuthenticated == true)
            {
                var user = await _userManager.GetUserAsync(User);
                if (user != null) return await RedirectToRoleHomeAsync(user);
            }

            return View(new LoginViewModel());
        }

        [HttpGet]
        public IActionResult Register()
        {
            return NotFound();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Register(RegisterOwnerViewModel model)
        {
            return NotFound();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(LoginViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = await _userManager.FindByEmailAsync(model.Email);

            if (user == null)
            {
                ModelState.AddModelError(string.Empty, "Invalid email or password.");
                return View(model);
            }

            if (user.CompanyId != null)
            {
                var company = await _db.Companies.FindAsync(user.CompanyId.Value);
                if (company == null || !company.IsActive)
                {
                    ModelState.AddModelError(string.Empty, "This account is not currently active. Contact your administrator.");
                    return View(model);
                }
            }

            var result = await _signInManager.PasswordSignInAsync(
                user,
                model.Password,
                model.RememberMe,
                lockoutOnFailure: true);

            if (result.Succeeded)
            {
                return await RedirectToRoleHomeAsync(user);
            }

            if (result.IsLockedOut)
            {
                var isDeactivated = user.LockoutEnd.HasValue && user.LockoutEnd.Value == DateTimeOffset.MaxValue;

                ModelState.AddModelError(string.Empty, isDeactivated
                    ? "This account has been deactivated. Contact your administrator."
                    : "This account is temporarily locked due to repeated failed attempts. Try again later.");

                return View(model);
            }

            ModelState.AddModelError(string.Empty, "Invalid email or password.");
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            await _signInManager.SignOutAsync();
            return RedirectToAction(nameof(Login));
        }

        // ---------- Change password (any signed-in user) ----------

        [HttpGet]
        [Authorize]
        [Route("/account/change-password")]
        public IActionResult ChangePassword()
        {
            return View(new ChangePasswordViewModel());
        }

        [HttpPost]
        [Authorize]
        [Route("/account/change-password")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return RedirectToAction(nameof(Login));
            }

            var result = await _userManager.ChangePasswordAsync(user, model.CurrentPassword, model.NewPassword);

            if (!result.Succeeded)
            {
                foreach (var error in result.Errors)
                {
                    ModelState.AddModelError(string.Empty, error.Description);
                }
                return View(model);
            }

            await _signInManager.RefreshSignInAsync(user);

            ViewBag.Success = true;
            return View(new ChangePasswordViewModel());
        }

        // ---------- Edit own profile (any signed-in user) ----------

        [HttpGet]
        [Authorize]
        [Route("/account/edit-profile")]
        public async Task<IActionResult> EditProfile()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return RedirectToAction(nameof(Login));

            ViewBag.PhoneRequired = await IsSmsRecipientAccountAsync(user);

            var model = new EditProfileViewModel
            {
                FullName = user.FullName,
                Email = user.Email ?? string.Empty,
                PhoneNumber = user.PhoneNumber
            };

            return View(model);
        }

        [HttpPost]
        [Authorize]
        [Route("/account/edit-profile")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditProfile(EditProfileViewModel model)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return RedirectToAction(nameof(Login));

            var phoneRequired = await IsSmsRecipientAccountAsync(user);
            ViewBag.PhoneRequired = phoneRequired;

            var normalizedPhone = string.IsNullOrWhiteSpace(model.PhoneNumber)
                ? null
                : PhoneNumberNormalizer.Normalize(model.PhoneNumber);
            if (phoneRequired && normalizedPhone == null)
                ModelState.AddModelError(nameof(model.PhoneNumber), "A phone number is required for SMS communications.");
            else if (normalizedPhone is { IsValid: false })
                ModelState.AddModelError(nameof(model.PhoneNumber), normalizedPhone.Error ?? "Enter a valid Kenyan mobile number.");

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            if (!string.Equals(user.Email, model.Email, StringComparison.OrdinalIgnoreCase))
            {
                var existing = await _userManager.FindByEmailAsync(model.Email);
                if (existing != null && existing.Id != user.Id)
                {
                    ModelState.AddModelError(nameof(model.Email), "A user with that email already exists.");
                    return View(model);
                }

                user.Email = model.Email;
                user.UserName = model.Email;
                user.NormalizedEmail = model.Email.ToUpperInvariant();
                user.NormalizedUserName = model.Email.ToUpperInvariant();
            }

            user.FullName = model.FullName;
            user.PhoneNumber = normalizedPhone?.Normalized;

            var result = await _userManager.UpdateAsync(user);

            if (!result.Succeeded)
            {
                foreach (var error in result.Errors)
                {
                    ModelState.AddModelError(string.Empty, error.Description);
                }
                return View(model);
            }

            await _signInManager.RefreshSignInAsync(user);

            ViewBag.Success = true;
            return View(model);
        }

        private async Task<bool> IsSmsRecipientAccountAsync(ApplicationUser user) =>
            await _userManager.IsInRoleAsync(user, AppRoles.Owner)
            || await _userManager.IsInRoleAsync(user, AppRoles.Staff);

        // ---------- Forgot / reset password (not signed in) ----------

        [HttpGet]
        [Route("/account/forgot-password")]
        public IActionResult ForgotPassword()
        {
            return View(new ForgotPasswordViewModel());
        }

        [HttpPost]
        [Route("/account/forgot-password")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = await _userManager.FindByEmailAsync(model.Email);

            // Deliberately shows the same confirmation either way - the
            // page never reveals whether an account exists for a given
            // address. The only difference is that a real email actually
            // goes out when there IS one behind it.
            if (user != null)
            {
                var token = await _userManager.GeneratePasswordResetTokenAsync(user);
                var resetLink = Url.Action(nameof(ResetPassword), "Account",
                    new { userId = user.Id, token }, Request.Scheme);

                var template = EmailTemplates.PasswordReset(user.FullName, resetLink ?? string.Empty);
                await _emailSender.SendAsync(
                    user.Email ?? model.Email, user.FullName,
                    template.Subject, template.Html, template.PlainText);
            }

            return View("ForgotPasswordConfirmation");
        }

        [HttpGet]
        [Route("/account/reset-password")]
        public IActionResult ResetPassword(string userId, string token)
        {
            if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(token))
            {
                return RedirectToAction(nameof(Login));
            }

            return View(new ResetPasswordViewModel { UserId = userId, Token = token });
        }

        [HttpPost]
        [Route("/account/reset-password")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            var user = await _userManager.FindByIdAsync(model.UserId);
            if (user == null)
            {
                ModelState.AddModelError(string.Empty, "This reset link is invalid or has expired.");
                return View(model);
            }

            var result = await _userManager.ResetPasswordAsync(user, model.Token, model.NewPassword);

            if (!result.Succeeded)
            {
                foreach (var error in result.Errors)
                {
                    ModelState.AddModelError(string.Empty, error.Description);
                }
                return View(model);
            }

            TempData["StatusMessage"] = "Your password has been reset. Sign in with your new password.";
            return RedirectToAction(nameof(Login));
        }

        [HttpGet]
        public IActionResult AccessDenied() => View(); 
        private async Task<IActionResult> RedirectToRoleHomeAsync(ApplicationUser user)
        {
            var roles = await _userManager.GetRolesAsync(user);
            if (roles.Contains(AppRoles.Tenant))
            {
                return RedirectToAction("Index", "Portal", new { area = "Tenant" });
            }

            if (roles.Contains(AppRoles.SuperAdmin) || roles.Contains(AppRoles.PlatformAdmin))
            {
                return RedirectToAction("Index", "Overview", new { area = "SuperAdmin" });
            }

            if (roles.Contains(AppRoles.Owner) || roles.Contains(AppRoles.Staff))
            {
                return RedirectToAction("Index", "Overview", new { area = "Dashboard" });
            }

            return RedirectToAction(nameof(AccessDenied));
        }
    }
}
