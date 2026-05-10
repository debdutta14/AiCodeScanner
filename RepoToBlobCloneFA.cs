using System.IO.Compression;
using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using Azure.Storage.Blobs;
using LibGit2Sharp;
using System.Text.Json.Serialization;

namespace Company.Function;

public class RepoToBlobCloneFA
{
    private readonly ILogger<RepoToBlobCloneFA> _logger;

    public RepoToBlobCloneFA(ILogger<RepoToBlobCloneFA> logger)
    {
        _logger = logger;
    }

    [Function("AzureRepoCloneToBlob")]
    public async Task<HttpResponseData> Run([HttpTrigger(AuthorizationLevel.Anonymous,"post")] HttpRequestData req)
    {
        _logger.LogInformation("Azure Repo scan started");

        try
        {
            var requestBody = await new StreamReader(req.Body).ReadToEndAsync();
            var request = JsonSerializer.Deserialize<RepoRequest>(requestBody);

            if (request == null ||
                string.IsNullOrWhiteSpace(request.RepoUrl) ||
                string.IsNullOrWhiteSpace(request.BranchName))
            {
                var badResponse = req.CreateResponse(HttpStatusCode.BadRequest);
                await badResponse.WriteStringAsync("Invalid request payload.");
                return badResponse;
            }

            string gitHubPat = Environment.GetEnvironmentVariable("GitHubPAT")!;
            string blobConnectionString = Environment.GetEnvironmentVariable("BlobConnectionString")!;
            string containerName = Environment.GetEnvironmentVariable("BlobContainerName")!;


            string tempPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());


            _logger.LogInformation("Cloning repository...");

             var cloneOptions = new CloneOptions
            {
                BranchName = request.BranchName,
                FetchOptions = { 
                    CredentialsProvider = (_url, _user, _cred) => new UsernamePasswordCredentials 
                        { 
                            Username = "github", 
                            Password = gitHubPat 
                        } 
                }
            };

            Repository.Clone(request.RepoUrl, tempPath, cloneOptions);
            _logger.LogInformation("Repository cloned successfully.");



            string zipPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.zip");

            ZipFile.CreateFromDirectory(tempPath, zipPath);

            _logger.LogInformation("Repository zipped.");


            BlobContainerClient containerClient = new BlobContainerClient(blobConnectionString, containerName);
            await containerClient.CreateIfNotExistsAsync();
            string blobName = $"{DateTime.UtcNow:yyyyMMddHHmmss}-{request.BranchName}.zip";
            BlobClient blobClient = containerClient.GetBlobClient(blobName);
            await using FileStream uploadFileStream = File.OpenRead(zipPath);

            await blobClient.UploadAsync(uploadFileStream, overwrite: true);


            // Directory.Delete(tempPath, true);
            // File.Delete(zipPath);

            

            var response = req.CreateResponse(HttpStatusCode.OK);

            await response.WriteStringAsync($"Repository cloned and uploaded successfully.\nBlob Name: {blobName}");
            return response;
        }
        catch(Exception e)
        {
            _logger.LogError(e, "Error processing repository.");
            var errorResponse = req.CreateResponse(HttpStatusCode.InternalServerError);
            await errorResponse.WriteStringAsync(e.Message);

            return errorResponse;
        }
    }
}

public class RepoRequest
{
    [JsonPropertyName("repoUrl")]
    public string RepoUrl { get; set; } = string.Empty;

    [JsonPropertyName("branchName")]
    public string BranchName { get; set; } = string.Empty;
}