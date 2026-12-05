namespace SmartBusinessHub.Api.Services;

/// <summary>Decimal money rules. Rounding: 2 decimals, half away from zero, per line.</summary>
public static class Money
{
    public static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
    public static decimal R4(decimal v) => Math.Round(v, 4, MidpointRounding.AwayFromZero);

    public readonly record struct LineAmounts(decimal Net, decimal Vat, decimal Total);

    /// <summary>
    /// Computes a line. <paramref name="discount"/> is a money amount for the whole line, in the same
    /// basis as the price (VAT-inclusive when <paramref name="pricesIncludeVat"/>).
    /// </summary>
    public static LineAmounts Line(decimal quantity, decimal unitPrice, decimal discount, decimal vatRatePercent, bool pricesIncludeVat)
    {
        if (quantity <= 0) throw new BusinessException("Quantity must be greater than zero.");
        if (unitPrice < 0) throw new BusinessException("Price cannot be negative.");
        if (discount < 0) throw new BusinessException("Discount cannot be negative.");
        if (vatRatePercent < 0 || vatRatePercent > 100) throw new BusinessException("VAT rate is invalid.");
        var gross = R2(quantity * unitPrice);
        if (discount > gross) throw new BusinessException("Discount cannot exceed the line amount.");
        var afterDiscount = gross - R2(discount);
        var rate = vatRatePercent / 100m;
        if (pricesIncludeVat)
        {
            var net = R2(afterDiscount / (1 + rate));
            return new(net, afterDiscount - net, afterDiscount);
        }
        var vat = R2(afterDiscount * rate);
        return new(afterDiscount, vat, afterDiscount + vat);
    }
}

/// <summary>A business rule violation: returned to the client as HTTP 400 with the message.</summary>
public class BusinessException(string message, string code = "business_rule") : Exception(message)
{
    public string Code { get; } = code;
}

public class NotFoundException(string message = "Record not found.") : Exception(message);

public class LicenseBlockedException(string message) : Exception(message);
