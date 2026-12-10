using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Quotes.Tests.Unit.Validation;

//Runs every DataAnnotations attribute on a request object, as AddValidation() does for minimal APIs
internal static class AnnotationValidator
{
    public static IReadOnlyList<ValidationResult> Validate(object model)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
        return results;
    }
}
