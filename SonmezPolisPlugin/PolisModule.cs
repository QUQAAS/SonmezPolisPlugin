using Autofac;
using AssettoServer.Server.Plugin;
using Microsoft.Extensions.Hosting;

namespace SonmezPolisPlugin;

public class PolisModule : AssettoServerModule<PolisConfiguration>
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<PolisPlugin>().AsSelf().As<IHostedService>().SingleInstance();
    }
}
