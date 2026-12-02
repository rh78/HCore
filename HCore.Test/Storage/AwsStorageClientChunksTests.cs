using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using HCore.Storage.Client.Impl;
using Moq;
using Xunit;

namespace HCore.Test.Storage
{
    /// <summary>
    /// A file uploaded in chunks gets the same headers as one uploaded at once, so Cache-Control is a header and not metadata.
    /// </summary>
    public class AwsStorageClientChunksTests
    {
        private const string BucketName = "bucket";

        private readonly Mock<IAmazonS3> _amazonS3 = new();

        private InitiateMultipartUploadRequest _initiateMultipartUploadRequest;

        public AwsStorageClientChunksTests()
        {
            _amazonS3
                .Setup(client => client.PutObjectAsync(It.IsAny<PutObjectRequest>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PutObjectResponse());

            _amazonS3
                .Setup(client => client.GetObjectAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new AmazonS3Exception("not found", ErrorType.Sender, "NoSuchKey", "request", HttpStatusCode.NotFound));

            _amazonS3
                .Setup(client => client.InitiateMultipartUploadAsync(It.IsAny<InitiateMultipartUploadRequest>(), It.IsAny<CancellationToken>()))
                .Callback((InitiateMultipartUploadRequest request, CancellationToken _) => _initiateMultipartUploadRequest = request)
                .ReturnsAsync(new InitiateMultipartUploadResponse() { UploadId = "upload-1" });
        }

        [Fact]
        public async Task InitializeChunksAsync_SetsCacheControlAsHeaderAndTheRestAsMetadataAsync()
        {
            var storageClient = new AwsStorageClientImpl(_amazonS3.Object, BucketName);

            var additionalHeaders = new Dictionary<string, string>()
            {
                { "DeveloperUuid", "1" },
                { "Cache-Control", "no-store, no-cache" }
            };

            var uploadId = await storageClient.InitializeChunksAsync("downloads", "download.zip", "application/zip", additionalHeaders, overwriteIfExists: false);

            Assert.Equal("upload-1", uploadId);
            Assert.Equal("no-store, no-cache", _initiateMultipartUploadRequest.Headers.CacheControl);
            Assert.Equal("application/zip", _initiateMultipartUploadRequest.ContentType);
            Assert.Equal("1", _initiateMultipartUploadRequest.Metadata["DeveloperUuid"]);
            Assert.DoesNotContain(_initiateMultipartUploadRequest.Metadata.Keys, key => key.EndsWith("cache-control", System.StringComparison.OrdinalIgnoreCase));
        }
    }
}
