namespace Roblox.Web.WebAPI.Models;

public class ApiPageResponse<T>
{
    public string previousPageCursor { get; set; }
    public string nextPageCursor { get; set; }
    public T[] data { get; set; }
}
