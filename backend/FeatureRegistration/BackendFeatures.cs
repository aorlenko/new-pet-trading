namespace TradingPets.Api.FeatureRegistration;

internal static class BackendFeatures
{
    public static IBackendFeature[] Discover()
    {
        return typeof(IBackendFeature).Assembly.GetTypes()
            .Where(type => type.IsClass && !type.IsAbstract && !type.ContainsGenericParameters
                && typeof(IBackendFeature).IsAssignableFrom(type))
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .Select(type => (IBackendFeature)Activator.CreateInstance(type)!)
            .ToArray();
    }
}
