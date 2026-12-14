using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Streamify.Abstractions
{
    public interface IUserSettings
    {
        string TwitchUserId { get;  }
        string TwitchUsername { get; }
        string StreamifyApiToken { get; }
    }
}
