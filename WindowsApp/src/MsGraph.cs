//
// Copyright (c) 2025 Charles Donohue
// This code is licensed under MIT license (see LICENSE file for details)
//

using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Broker;
using System;
using System.Net.Http;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace MsGraph;

public class MsGraph
{
	[System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr GetConsoleWindow();

	private IntPtr Hwnd { get; init; }
	public MsGraph(string clientId, string tenant, IntPtr hwnd = 0)
	{
		Hwnd = hwnd;
		if (Hwnd == IntPtr.Zero)
		{
			GetConsoleWindow();
		}
		CreateApplication(clientId, tenant);
	}
	
	private static IPublicClientApplication? _clientApp; 
	public static IPublicClientApplication? PublicClientApp { get { return _clientApp; } }
	
	private static void CreateApplication(string clientId, string tenant)
	{
		try
		{
			string instance = "https://login.microsoftonline.com/";
			var builder = PublicClientApplicationBuilder.Create(clientId)
			  .WithAuthority($"{instance}{tenant}")
			  .WithDefaultRedirectUri();
			var brokerOptions = new BrokerOptions(BrokerOptions.OperatingSystems.Windows);
			var builderWithBroker = BrokerExtension.WithBroker(builder, brokerOptions);
			_clientApp = builderWithBroker.Build();
			//		active_directory_wpf_msgraph_v2.TokenCacheHelper.EnableSerialization(_clientApp.UserTokenCache);
		}
		catch (Exception ex) 
		{
			Console.WriteLine(ex);
		}
	}

	private readonly SemaphoreSlim AuthorizationSemaphore = new SemaphoreSlim(1, 1);
	private AuthenticationResult? _authCache = null;

	public async Task<AuthenticationResult?> GetAuth(string[]? scopes = null)
	{
		if (scopes == null || scopes.Length == 0)
		{
			scopes = new string[] { "Presence.Read", "User.Read", "profile", "email", "User.ReadBasic.All" };
		}

		await AuthorizationSemaphore.WaitAsync();
		try
		{
			if (_authCache != null && (_authCache.ExpiresOn > DateTime.UtcNow))
			{
				return _authCache;
			}

			AuthenticationResult? authResult = null;
			var app = PublicClientApp;
			if (app == null)
			{
				return null;
			}
			IAccount account = Microsoft.Identity.Client.PublicClientApplication.OperatingSystemAccount;
			try
			{
				Console.WriteLine("Getting auth for teams...");
				authResult = await app.AcquireTokenSilent(scopes, account).ExecuteAsync();
			}
			catch (MsalUiRequiredException ex)
			{
				System.Diagnostics.Debug.WriteLine($"MsalUiRequiredException: {ex.Message}");

				try
				{
					Console.WriteLine("Getting auth for teams with UI...");
					authResult = await app.AcquireTokenInteractive(scopes)
										  .WithAccount(account)
										  .WithParentActivityOrWindow(Hwnd)
										  .WithPrompt(Microsoft.Identity.Client.Prompt.NoPrompt)
										  .ExecuteAsync();
				}
				catch (MsalException)
				{
					Console.WriteLine("Auth for Teams failed (1).");
				}
			}
			catch (Exception e)
			{
				Console.WriteLine($"Auth for Teams failed: {e.Message}.");
				return null;
			}

			_authCache = authResult;
			Console.WriteLine("Auth for Teams acquired.");
			return authResult;
		}
		finally
		{
			AuthorizationSemaphore.Release();
		}
	}

	public record struct GraphResponse
	{
		public string Content;
		public System.Net.HttpStatusCode Status;
	}

	public async Task<GraphResponse> CallGraphApi(string graphEndpoint, string[]? scopes = null)
	{
		string url = $"https://graph.microsoft.com/v1.0/{graphEndpoint}";
		var auth = await GetAuth(scopes);
		if (auth != null)
		{
			string token = auth.AccessToken;
			var httpClient = new HttpClient();
			httpClient.Timeout = TimeSpan.FromSeconds(30);
			// Default is 100s
			var request = new HttpRequestMessage(HttpMethod.Get, url);
			request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
			var response = await httpClient.SendAsync(request);
			string content = await response.Content.ReadAsStringAsync();
			return new GraphResponse() { Content = content, Status = response.StatusCode };
		}
		return new GraphResponse() { Content = string.Empty, Status = System.Net.HttpStatusCode.Unauthorized };
	}

	public async Task<byte[]> CallGraphApiBytes(string graphEndpoint, string[]? scopes = null)
	{
		string url = $"https://graph.microsoft.com/v1.0/{graphEndpoint}";
		var auth = await GetAuth(scopes);
		if (auth != null)
		{
			string token = auth.AccessToken;
			var httpClient = new HttpClient();
			httpClient.Timeout = TimeSpan.FromSeconds(30);
			// Default is 100s
			var request = new HttpRequestMessage(HttpMethod.Get, url);
			request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
			var response = await httpClient.SendAsync(request);
			byte[] content = await response.Content.ReadAsByteArrayAsync();
			return content;
		}
		return Array.Empty<byte>();
	}
}

public class TeamsPresenceMonitor
{
	public event Action<Availability>? OnChange;

    MsGraph? MsGraph { get; set; }

	TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(5);

    IntPtr Hwnd;

    public TeamsPresenceMonitor(string clientId, string tenant, IntPtr hwnd = 0)
	{
        Hwnd = hwnd;
        SetId(clientId, tenant);
    }

    public void SetId(string clientId, string tenant)
    {
		if (clientId != string.Empty && tenant != string.Empty)
		{
			try
			{
				MsGraph = new(clientId, tenant, Hwnd);
			}
			catch (Exception)
			{
                MsGraph = null;
            }
		}
    }

    public async Task Run(CancellationToken ct)
	{
		while (!ct.IsCancellationRequested)
		{
			if (MsGraph != null)
			{
				try 
				{
					var response = await MsGraph.CallGraphApi("me/presence", new[] { "Presence.Read" });
					if (response.Status == System.Net.HttpStatusCode.OK)
					{
						var availability = System.Text.Json.JsonSerializer.Deserialize<Availability>(response.Content);
                        OnChange?.Invoke(availability ?? new());
					}	
				}
				catch (Exception ex)
				{
					Console.WriteLine($"Error calling Graph API: {ex.Message}");
                }
            }
			await Task.Delay((int)PollInterval.TotalMilliseconds, ct);
        }
    }
}

public enum AvailabilityStatus
{
	Available,
	Busy,
	DoNotDisturb,
	BeRightBack,
	Away,
	ApperAway,
	Offline,
	Unknown
}

public class Availability
{
	public string id { get; set; } = "";

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public AvailabilityStatus availability { get; set; } = AvailabilityStatus.Unknown;
	public string activity { get; set; } = "";
}
