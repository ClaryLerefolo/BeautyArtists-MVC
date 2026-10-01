using BeautyArtists.Data;
using BeautyArtists.Models;
using BeautyArtists.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;
using System;
using System.ComponentModel.DataAnnotations;
using System.Text;
using System.Threading.Tasks;

namespace BeautyArtists.Areas.Identity.Pages.Account
{
    public class RegisterArtistModel : PageModel
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly IEmailSender _emailSender;
        private readonly IReferralService _referralService;

        public RegisterArtistModel(
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            RoleManager<IdentityRole> roleManager,
            IEmailSender emailSender,
            ApplicationDbContext context,
            IReferralService referralService)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _roleManager = roleManager;
            _emailSender = emailSender;
            _referralService = referralService;
        }

        [BindProperty]
        public InputModel Input { get; set; } = new();

        public class InputModel
        {
            [Required]
            public string FirstName { get; set; }

            [Required]
            public string LastName { get; set; }

            [Required]
            [EmailAddress]
            public string Email { get; set; }

            [Display(Name = "Referral Code (Optional)")]
            [StringLength(20)]
            public string? ReferralCode { get; set; }

            [Required]
            [DataType(DataType.Password)]
            public string Password { get; set; }

            [DataType(DataType.Password)]
            [Compare("Password", ErrorMessage = "The password and confirmation password do not match.")]
            public string ConfirmPassword { get; set; }

            // ??? ? POLICY AGREEMENT ???
            public bool HasAgreedToPolicy { get; set; }
        }

        public async Task<IActionResult> OnPostAsync()
        {
            // ??? ? CHECK POLICY AGREEMENT ???
            if (!Input.HasAgreedToPolicy)
            {
                ModelState.AddModelError(string.Empty, "You must agree to the Cancellation & Rescheduling Policy before registering.");
                return Page();
            }

            if (ModelState.IsValid)
            {
                var user = new ApplicationUser
                {
                    UserName = Input.Email,
                    Email = Input.Email,
                    FirstName = Input.FirstName,
                    LastName = Input.LastName
                };

                var result = await _userManager.CreateAsync(user, Input.Password);
                if (result.Succeeded)
                {
                    if (!await _roleManager.RoleExistsAsync("Artist"))
                    {
                        await _roleManager.CreateAsync(new IdentityRole("Artist"));
                    }

                    var roleResult = await _userManager.AddToRoleAsync(user, "Artist");
                    if (!roleResult.Succeeded)
                    {
                        foreach (var error in roleResult.Errors)
                        {
                            ModelState.AddModelError(string.Empty, $"Role Error: {error.Description}");
                        }
                        return Page();
                    }

                    // ???????????????????????????????????????????????????????????
                    // REFERRAL SYSTEM
                    // 1. Generate this artist's own referral code
                    // 2. If they entered someone's code, credit that referrer
                    // ???????????????????????????????????????????????????????????
                    try
                    {
                        // ??? 1. Generate + save this user's own code ???
                        var newCode = await _referralService.GenerateUniqueCodeAsync(
                            string.IsNullOrEmpty(user.FirstName) ? "USER" : user.FirstName);

                        user.ReferralCode = newCode;
                        await _userManager.UpdateAsync(user);

                        Console.WriteLine($"? Referral code generated for {user.Email}: {newCode}");

                        // ??? 2. Did they enter someone's code on signup? ???
                        if (!string.IsNullOrWhiteSpace(Input.ReferralCode))
                        {
                            var validation = await _referralService.ValidateCodeAsync(
                                Input.ReferralCode, user.Id);

                            if (validation.Success && !string.IsNullOrEmpty(validation.ReferrerUserId))
                            {
                                await _referralService.CreateReferralAsync(
                                    validation.ReferrerUserId,
                                    user.Id,
                                    Input.ReferralCode);

                                Console.WriteLine($"? Referral recorded: {user.Email} was referred by {validation.ReferrerName} ({validation.ReferrerUserId})");
                            }
                            else
                            {
                                // Invalid code — don't block registration
                                Console.WriteLine($"?? Referral code '{Input.ReferralCode}' rejected for {user.Email}: {validation.Message}");
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        // Never let referral failure crash registration
                        Console.WriteLine($"? Referral setup failed for {user.Email}: {ex.Message}");
                    }

                    // ???????????????????????????????????????????????????????????
                    // EMAIL CONFIRMATION
                    // ???????????????????????????????????????????????????????????
                    var code = await _userManager.GenerateEmailConfirmationTokenAsync(user);
                    code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(code));

                    var callbackUrl = Url.Page(
                        "/Account/ConfirmEmail",
                        pageHandler: null,
                        values: new { area = "Identity", userId = user.Id, code = code },
                        protocol: Request.Scheme,
                        host: Request.Host.Value);

                    try
                    {
                        await _emailSender.SendEmailAsync(Input.Email, "Confirm your RubiOr Account",
                            $"<h3>Welcome {Input.FirstName}!</h3><p>Please confirm your account by <a href='{callbackUrl}'>clicking here</a>.</p>");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"? Email send failed for {Input.Email}: {ex.Message}");
                        Console.WriteLine($"?? Confirmation link: {callbackUrl}");
                    }

                    return RedirectToPage("RegisterConfirmation", new { email = Input.Email });
                }

                foreach (var error in result.Errors)
                {
                    ModelState.AddModelError(string.Empty, error.Description);
                }
            }

            return Page();
        }
    }
}