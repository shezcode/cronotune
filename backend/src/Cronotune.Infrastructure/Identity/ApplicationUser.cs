using Microsoft.AspNetCore.Identity;

namespace Cronotune.Infrastructure.Identity;

// spec.md §4.2: the ASP.NET Identity users table plus display_name. Guests never get a row (§3.1).
public class ApplicationUser : IdentityUser<Guid>
{
    // required: a registered user always has a name. Note it rules out APIs with a new() constraint on the user
    // type, such as MapIdentityApi<TUser>; auth endpoints are hand-written instead (step 4.2).
    public required string DisplayName { get; set; }
}
