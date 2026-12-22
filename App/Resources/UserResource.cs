using App.Models;
using Cube.Data.Models;

namespace App.Resources;

public sealed class UserResource : ModelResource<User>
{
    public override object ToOutput(User user) =>
        new
        {
            id = user.Id,
            email = user.Email,
        };
}
