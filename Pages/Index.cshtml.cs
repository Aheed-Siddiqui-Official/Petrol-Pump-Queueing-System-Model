using Microsoft.AspNetCore.Mvc.RazorPages;
using PetrolQueueCalculator.Services;

namespace PetrolQueueCalculator.Pages;

public class IndexModel : PageModel
{
    private readonly QueueEngine _engine;

    public IndexModel(QueueEngine engine)
    {
        _engine = engine;
    }

    public void OnGet()
    {
    }
}
