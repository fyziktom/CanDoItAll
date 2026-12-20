using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace CanDoItAll.Web.Api;

// For handlers reading HttpRequest directly, Accepts<TBody> names the API Explorer parameter after the body type.
[AttributeUsage(AttributeTargets.Parameter)]
internal sealed class OpenApiBodyNameAttribute<TBody> : Attribute, IModelNameProvider {
    public string Name => typeof(TBody).Name;
}
