using Intake.Application.Products;
using Intake.Data;
using Intake.Domain.Products;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Intake.Web;

[AttributeUsage(AttributeTargets.Class)]
public sealed class RequireProductAttribute : Attribute, IAsyncPageFilter
{
    private readonly ProductId _product;

    public RequireProductAttribute(ProductId product)
    {
        _product = product;
    }

    public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context) => Task.CompletedTask;

    public async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        var gate = context.HttpContext.RequestServices.GetRequiredService<IEntitlementGate>();
        var tenant = context.HttpContext.RequestServices.GetRequiredService<TenantContext>();
        if (!await gate.IsEnabledAsync(_product, context.HttpContext.RequestAborted))
        {
            var label = _product switch
            {
                ProductId.Intake => "intake",
                ProductId.Forms => "forms",
                ProductId.Crm => "CRM",
                _ => "that product"
            };
            var name = string.IsNullOrWhiteSpace(tenant.Name) ? "This firm" : tenant.Name;
            context.Result = new ContentResult
            {
                StatusCode = StatusCodes.Status404NotFound,
                ContentType = "text/plain; charset=utf-8",
                Content = name + " does not include " + label + "."
            };
            return;
        }

        await next();
    }
}
