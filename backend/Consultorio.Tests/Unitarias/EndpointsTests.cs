using System.Reflection;
using Consultorio.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;

namespace Consultorio.Tests.Unitarias;

/// <summary>
/// Regla: la API valida el permiso en cada endpoint. Cada acción declara exactamente uno de:
/// [Permiso], [PermisoEnAlguna], [CualquierUsuario] o [AllowAnonymous] (en el método o en su controlador).
/// </summary>
public sealed class EndpointsTests
{
    public static IEnumerable<MethodInfo> Endpoints() =>
        typeof(Program).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
            .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any());

    private static bool Tiene<T>(MethodInfo m) where T : Attribute =>
        m.GetCustomAttribute<T>() is not null || m.DeclaringType!.GetCustomAttribute<T>() is not null;

    [Fact]
    public void Hay_endpoints_que_revisar()
    {
        Assert.True(Endpoints().Count() >= 20);
    }

    [Fact]
    public void Cada_endpoint_declara_su_permiso_o_que_es_publico()
    {
        var problemas = Endpoints()
            .Select(m => (m, n: new[] { Tiene<PermisoAttribute>(m), Tiene<PermisoEnAlgunaAttribute>(m), Tiene<CualquierUsuarioAttribute>(m), Tiene<AllowAnonymousAttribute>(m) }.Count(x => x)))
            .Where(x => x.n != 1)
            .Select(x => $"{x.m.DeclaringType!.Name}.{x.m.Name}: {(x.n == 0 ? "sin declarar" : "más de una declaración")}")
            .ToList();

        Assert.Empty(problemas);
    }

    [Fact]
    public void Los_unicos_endpoints_anonimos_son_login_y_datos_publicos()
    {
        var anonimos = Endpoints().Where(Tiene<AllowAnonymousAttribute>)
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}").Order().ToList();

        Assert.Equal(["AuthController.Login", "SistemaController.ConsultorioPublico"], anonimos);
    }
}
