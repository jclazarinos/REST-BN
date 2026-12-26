using System.ComponentModel.DataAnnotations;

namespace RestSistem.Application.Common.Validacion;

/// <summary>Cantidad de un insumo: mayor que cero, hasta tres decimales (se combina con MaximoDecimales).</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class CantidadAttribute : RangeAttribute
{
    public const string Maximo = "9999999.999";

    public CantidadAttribute() : base(typeof(decimal), "0.001", Maximo)
    {
        ParseLimitsInInvariantCulture = true;
        ConvertValueInInvariantCulture = true;
        ErrorMessage = "{0} debe ser mayor que 0 y hasta " + Maximo + ".";
    }
}

/// <summary>Como <see cref="CantidadAttribute"/>, pero admite 0 (un mínimo, un conteo o un costo).</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class CantidadOCeroAttribute : RangeAttribute
{
    public CantidadOCeroAttribute() : base(typeof(decimal), "0", CantidadAttribute.Maximo)
    {
        ParseLimitsInInvariantCulture = true;
        ConvertValueInInvariantCulture = true;
        ErrorMessage = "{0} debe estar entre 0 y " + CantidadAttribute.Maximo + ".";
    }
}
