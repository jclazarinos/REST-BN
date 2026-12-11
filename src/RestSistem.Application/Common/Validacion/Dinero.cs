using System.ComponentModel.DataAnnotations;

namespace RestSistem.Application.Common.Validacion;

/// <summary>
/// Monto de dinero en un Request: entre 0.01 y el máximo de numeric(10,2).
/// Los límites se leen en cultura invariante: con es-PE ("0,01") un [Range] con textos se interpretaría mal.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class MontoAttribute : RangeAttribute
{
    public const string Maximo = "99999999.99";

    public MontoAttribute() : base(typeof(decimal), "0.01", Maximo)
    {
        ParseLimitsInInvariantCulture = true;
        ConvertValueInInvariantCulture = true;
        ErrorMessage = "{0} debe estar entre 0.01 y " + Maximo + ".";
    }
}

/// <summary>
/// Rechaza más decimales de los que guarda la columna. Sin esto, 12.555 entraría y la BD lo redondearía
/// en silencio a 12.56: el cliente creería haber guardado otro precio.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class MaximoDecimalesAttribute(int decimales) : ValidationAttribute
{
    public int Decimales { get; } = decimales;

    public override bool IsValid(object? value) =>
        value is not decimal monto || decimal.Round(monto, Decimales) == monto;

    public override string FormatErrorMessage(string name) => $"{name} admite como máximo {Decimales} decimales.";
}
