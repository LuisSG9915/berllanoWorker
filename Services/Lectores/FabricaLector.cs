using berllanoWorker.Interfaces;

namespace berllanoWorker.Services.Lectores;

// Elige la implementacion del lector segun appsettings: "Biometria": { "Marca": "DigitalPersona" }.
// Para agregar otra marca: crear una clase que implemente ILectorHuella y sumarla al switch.
public static class FabricaLector
{
    public static ILectorHuella Crear(IServiceProvider sp)
    {
        var cfg = sp.GetRequiredService<IConfiguration>();
        var marca = cfg.GetValue<string>("Biometria:Marca");
        if (string.IsNullOrWhiteSpace(marca)) marca = "DigitalPersona";

        return marca.Trim().ToLowerInvariant() switch
        {
            "digitalpersona" or "uareu" or "u.are.u" =>
                new DigitalPersonaLector(sp.GetRequiredService<ILogger<DigitalPersonaLector>>()),
            _ => new LectorNoDisponible(marca,
                $"La marca de lector '{marca}' no esta soportada por este worker (Biometria:Marca)."),
        };
    }
}
