using Intake.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages;

public class IndexModel : PageModel
{
    private readonly IConfiguration _config;
    private readonly UserManager<AppUser> _users;

    public IndexModel(IConfiguration config, UserManager<AppUser> users)
    {
        _config = config;
        _users = users;
    }

    public bool ShowDemo => _config.GetValue("Demo:ShowMfaCode", false);
    public bool Platform { get; private set; }

    public async Task OnGet()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            var user = await _users.GetUserAsync(User);
            Platform = user?.IsPlatformAdmin == true;
        }
    }
}
