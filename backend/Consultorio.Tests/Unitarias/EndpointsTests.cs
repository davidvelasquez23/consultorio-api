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

    /// <summary>Decisión del usuario: cada gráfica del dashboard con el permiso de su origen.</summary>
    [Theory]
    [InlineData("GraficaPacientes", "PAC-01,CLI-05")]
    [InlineData("GraficaIngresos", "REP-01")]
    [InlineData("GraficaUtilidad", "REP-03")]
    [InlineData("Indicadores", "PAC-01,CLI-05,REP-01,REP-03")]
    public void Las_graficas_del_dashboard_exigen_el_permiso_de_su_origen(string metodo, string pantallas)
    {
        var m = Endpoints().Single(e => e.DeclaringType == typeof(Consultorio.Api.Controllers.DashboardController) && e.Name == metodo);
        var una = m.GetCustomAttribute<PermisoAttribute>();
        var alguna = m.GetCustomAttribute<PermisoEnAlgunaAttribute>();
        Assert.Equal(pantallas, una?.Pantalla ?? string.Join(',', alguna!.Pantallas));
        Assert.Equal(Acciones.Ver, una?.Accion ?? alguna!.Accion);
    }

    [Fact]
    public void Los_unicos_endpoints_anonimos_son_login_y_datos_publicos()
    {
        var anonimos = Endpoints().Where(Tiene<AllowAnonymousAttribute>)
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}").Order().ToList();

        Assert.Equal(["AuthController.Login", "SistemaController.ConsultorioPublico"], anonimos);
    }
}
