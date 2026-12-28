using System.Linq;

using Involver.Extensions;

using Microsoft.AspNetCore.Mvc.ModelBinding;

using NUnit.Framework;

namespace InvolverTest.Extensions;

/// <summary>
/// <see cref="ModelStateExtensions"/> 的測試
/// </summary>
[TestFixture]
public class ModelStateExtensionsTests
{
    private const string Key = "Article.Content";

    /// <summary>
    /// 解析後會大量展開的內容
    /// </summary>
    private static readonly string ComplexHtml =
        "<p>" + string.Concat(Enumerable.Range(0, 400).Select(i => $"<b id={i}>")) + string.Concat(Enumerable.Repeat("<p>x", 1_000));

    [Test]
    public void AddErrorIfTooComplex_WithComplexContent_AddsErrorToField()
    {
        var modelState = new ModelStateDictionary();

        modelState.AddErrorIfTooComplex(Key, ComplexHtml);

        Assert.That(modelState[Key]!.Errors.Single().ErrorMessage, Is.EqualTo(ModelStateExtensions.ContentTooComplexMessage));
    }

    [TestCase(null)]
    [TestCase("<p>一般內容</p>")]
    public void AddErrorIfTooComplex_WithOrdinaryContent_KeepsStateValid(string? html)
    {
        var modelState = new ModelStateDictionary();

        modelState.AddErrorIfTooComplex(Key, html!);

        Assert.That(modelState.IsValid, Is.True);
    }

    [Test]
    public void AddErrorIfTooComplex_WhenFieldAlreadyInvalid_KeepsOriginalErrorOnly()
    {
        var modelState = new ModelStateDictionary();
        modelState.AddModelError(Key, "太長");

        modelState.AddErrorIfTooComplex(Key, ComplexHtml);

        Assert.That(modelState[Key]!.Errors.Single().ErrorMessage, Is.EqualTo("太長"));
    }
}
