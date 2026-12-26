// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using System.Threading.Tasks;
using Testcontainers.MongoDb;
using Xunit;

namespace EricksonLopez.Pagination.MongoDB.Tests;

public class MongoDbFixture : IAsyncLifetime
{
    public MongoDbContainer? Container { get; private set; }

    public bool IsDockerAvailable { get; private set; } = true;

    public async Task InitializeAsync()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DOCKER_HOST")))
            {
                bool hasLocalDaemon = OperatingSystem.IsWindows()
                    ? Directory.GetFiles(@"\\.\pipe\", "docker_engine").Length > 0
                    : File.Exists("/var/run/docker.sock");

                if (!hasLocalDaemon)
                {
                    IsDockerAvailable = false;
                    return;
                }
            }

            Container = new MongoDbBuilder("mongo:6.0").Build();
            await Container.StartAsync();
        }
        catch
        {
            IsDockerAvailable = false;
        }
    }

    public async Task DisposeAsync()
    {
        if (Container != null)
        {
            try
            {
                await Container.DisposeAsync();
            }
            catch
            {
                // Ignore cleanup failure when Docker daemon is unavailable.
            }
        }
    }
}
