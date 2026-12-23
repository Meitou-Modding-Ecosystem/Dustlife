// Dustlife (A-Life for Kenshi) for Meitou: the multiplayer part. Author: PZA. Licence: GPLv3 or later.
using Meitou.Modding;

namespace Dustlife.Net;

public static class Hook
{
    public static void Register(ModContext context)
    {
        Admin.Register(context);
        context.Log("multiplayer: admins on the server's pza-admins.txt can run the dustlife commands");
    }
}
