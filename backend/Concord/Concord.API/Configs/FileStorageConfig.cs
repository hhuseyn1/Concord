using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Concord.Domain.Exceptions;
using Concord.Infrastructure.Services.Storage;
using Concord.Infrastructure.Settings;
using Microsoft.Extensions.FileProviders;

namespace Concord.API.Configs;

public static class FileStorageConfig
{
    public static IServiceCollection AddFileStorage(this IServiceCollection services, IConfiguration configuration, IWebHostEnvironment environment)
    {
        var settings = configuration.GetSection(nameof(BlobStorageSettings)).Get<BlobStorageSettings>();

        if (!environment.IsProduction() || string.IsNullOrWhiteSpace(settings?.ConnectionString))
        {
            EnsureWebRoot(environment);
            services.AddScoped<IFileStorage, LocalFileStorage>();
            return services;
        }

        if (string.IsNullOrWhiteSpace(settings.PublicContainerName))
            throw new MissingSettingException(nameof(BlobStorageSettings.PublicContainerName));

        if (string.IsNullOrWhiteSpace(settings.PrivateContainerName))
            throw new MissingSettingException(nameof(BlobStorageSettings.PrivateContainerName));

        var publicContainer = new BlobContainerClient(settings.ConnectionString, settings.PublicContainerName);
        var privateContainer = new BlobContainerClient(settings.ConnectionString, settings.PrivateContainerName);

        publicContainer.CreateIfNotExists(PublicAccessType.Blob);
        privateContainer.CreateIfNotExists(PublicAccessType.None);

        // Creating is skipped for a container that already exists, which may have been public.
        if (privateContainer.GetProperties().Value.PublicAccess is not (null or PublicAccessType.None))
            throw new InvalidOperationException($"Blob container '{settings.PrivateContainerName}' holds private attachments but allows public access.");

        services.AddSingleton(new AzureBlobContainers(publicContainer, privateContainer));
        services.AddScoped<IFileStorage, AzureBlobFileStorage>();

        return services;
    }

    // ASP.NET leaves the web root unset when the folder is missing at startup, as in a fresh container.
    private static void EnsureWebRoot(IWebHostEnvironment environment)
    {
        if (string.IsNullOrEmpty(environment.WebRootPath))
            environment.WebRootPath = Path.Combine(environment.ContentRootPath, "wwwroot");

        Directory.CreateDirectory(Path.Combine(environment.WebRootPath, "uploads"));

        if (environment.WebRootFileProvider is NullFileProvider)
            environment.WebRootFileProvider = new PhysicalFileProvider(environment.WebRootPath);
    }
}
