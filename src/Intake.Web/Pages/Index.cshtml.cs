using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web.Pages;

public class IndexModel : PageModel
{
    private readonly IConfiguration _config;

    public IndexModel(IConfiguration config)
    {
        _config = config;
    }

    public bool ShowDemo => _config.GetValue("Demo:ShowMfaCode", false);

    public void OnGet()
    {
    }
}
