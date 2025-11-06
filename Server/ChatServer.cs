using Common;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Server
{
    internal class ChatServer
    {
        private readonly TcpListener _listener;
        private readonly ConcurrentDictionary<string, (TcpClient Client, StreamWriter Writer)> _clients = new();

        public ChatServer(int port = 6464)
        {
            _listener = new TcpListener(IPAddress.Any, port);
        }

        public async Task StartAsync()
        {
            _listener.Start();
            Console.WriteLine("Server started...");

            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync();
                _ = HandleClientAsync(client);
            }
        }

        private async Task HandleClientAsync(TcpClient client)
        {
            var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };

            string? userName = null;

            try
            {
                // Simple user introduction
                userName = await AuthenticateUserAsync(reader, writer, client);
                if (userName == null) return;

                Console.WriteLine($"{userName} connected.");
                await BroadcastMessageAsync($"{userName} has joined the chat.", isSystem: true);

                // Process incoming messages and broadcast them
                await ProcessClientMessagesAsync(userName, reader);

            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error with client {userName}: {ex.Message}");
            }
            finally
            {
                // Disconnect and notify others
                await DisconnectUserAsync(userName, client);
            }
        }

        private async Task<string?> AuthenticateUserAsync(StreamReader reader, StreamWriter writer, TcpClient client)
        {
            var userName = await reader.ReadLineAsync();
            if (string.IsNullOrWhiteSpace(userName) || _clients.ContainsKey(userName))
            {
                await writer.WriteLineAsync(JsonSerializer.Serialize(new Message
                {
                    Content = "ERROR: Invalid or duplicate username.",
                    TargetUser = null
                }));
                client.Close();
                return null;
            }

            _clients[userName] = (client, writer);
            return userName;
        }

        private async Task ProcessClientMessagesAsync(string userName, StreamReader reader)
        {
            string? line;
            while ((line = await reader.ReadLineAsync()) != null)
            {
                var message = JsonSerializer.Deserialize<Message>(line);
                if (message == null) continue;

                // Always broadcast incoming messages; no commands or private messages
                await BroadcastMessageAsync(message.Content, userName);
            }
        }

        private async Task DisconnectUserAsync(string? userName, TcpClient client)
        {
            if (userName != null)
            {
                _clients.TryRemove(userName, out _);
                await BroadcastMessageAsync($"{userName} has left the chat.", isSystem: true);
            }
            client.Close();
        }


        private async Task BroadcastMessageAsync(string message, string? sender = null, bool isSystem = false)
        {
            var formattedMessage = sender != null ? $"{sender}: {message}" : message;

            var tasks = _clients.Select(async kvp =>
            {
                var (_, writer) = kvp.Value;
                try
                {
                    await writer.WriteLineAsync(JsonSerializer.Serialize(new Message
                    {
                        Content = formattedMessage,
                        TargetUser = null,
                        IsSystem = isSystem
                    }));
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error sending message to {kvp.Key}: {ex.Message}");
                }
            });

            // Wait for all messages to be sent
            await Task.WhenAll(tasks);
        }
    }
}
