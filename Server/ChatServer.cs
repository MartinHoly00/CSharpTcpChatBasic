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
        private enum ChatModeType { Undecided, Group, Direct }
        private sealed class ClientMode
        {
            public ChatModeType Mode { get; set; } = ChatModeType.Undecided;
            public string? TargetUser { get; set; }
        }
        private readonly ConcurrentDictionary<string, ClientMode> _clientModes = new();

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

                // Initialize mode as undecided and prompt user for choice
                _clientModes[userName] = new ClientMode { Mode = ChatModeType.Undecided };
                await SendToUserAsync(userName, "Choose chat mode: type 'group' to enter group chat, or type a username (or @username) to start a direct chat.", isSystem: true);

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

                var mode = _clientModes.GetOrAdd(userName, _ => new ClientMode());

                if (mode.Mode == ChatModeType.Undecided)
                {
                    var selection = (message.Content ?? string.Empty).Trim();
                    if (string.Equals(selection, "group", StringComparison.OrdinalIgnoreCase) || selection == "1" || selection.Equals("/group", StringComparison.OrdinalIgnoreCase))
                    {
                        mode.Mode = ChatModeType.Group;
                        mode.TargetUser = null;
                        await SendToUserAsync(userName, "You are now in the group chat. Start typing to message everyone.", isSystem: true);
                        continue;
                    }

                    string target = selection.StartsWith("@") ? selection[1..] : selection;
                    if (!string.IsNullOrWhiteSpace(target))
                    {
                        mode.Mode = ChatModeType.Direct;
                        mode.TargetUser = target;

                        if (_clients.ContainsKey(target))
                        {
                            await SendToUserAsync(userName, $"Direct chat with '{target}' selected. Your messages will be sent privately.", isSystem: true);
                        }
                        else
                        {
                            await SendToUserAsync(userName, $"Direct chat selected, but user '{target}' is not online yet. Messages will be delivered only when they are connected.", isSystem: true);
                        }
                        continue;
                    }

                    await SendToUserAsync(userName, "Invalid selection. Type 'group' or a username (or @username).", isSystem: true);
                    continue;
                }

                var input = (message.Content ?? string.Empty).Trim();
                if (string.Equals(input, "/group", StringComparison.OrdinalIgnoreCase))
                {
                    mode.Mode = ChatModeType.Group;
                    mode.TargetUser = null;
                    await SendToUserAsync(userName, "Switched to GROUP chat. Your messages go to everyone. Type '@username' to switch to a direct chat, or '/dm username'. Type '@group' or '/group' anytime to return here.", isSystem: true);
                    continue;
                }
                if (input.StartsWith("/dm ", StringComparison.OrdinalIgnoreCase))
                {
                    var parts = input.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length == 2)
                    {
                        mode.Mode = ChatModeType.Direct;
                        mode.TargetUser = parts[1].TrimStart('@');
                        await SendToUserAsync(userName, $"Switched to DIRECT chat with '{mode.TargetUser}'. Only you two will see messages. Type '@group' or '/group' to go back to group chat. You can also switch to someone else by typing '@otherUser' or '/dm otherUser'.", isSystem: true);
                        continue;
                    }
                }

                if (string.Equals(input, "@group", StringComparison.OrdinalIgnoreCase))
                {
                    mode.Mode = ChatModeType.Group;
                    mode.TargetUser = null;
                    await SendToUserAsync(userName, "Switched to GROUP chat. Your messages go to everyone. Type '@username' to switch to a direct chat, or '/dm username'.", isSystem: true);
                    continue;
                }

                if (mode.Mode == ChatModeType.Group && input.StartsWith("@") && input.Length > 1 && !input.Contains(' '))
                {
                    var targetFromAt = input[1..];
                    if (!string.IsNullOrWhiteSpace(targetFromAt))
                    {
                        mode.Mode = ChatModeType.Direct;
                        mode.TargetUser = targetFromAt;
                        if (_clients.ContainsKey(targetFromAt))
                        {
                            await SendToUserAsync(userName, $"Switched to DIRECT chat with '{targetFromAt}'. Type '@group' or '/group' to return to group chat.", isSystem: true);
                        }
                        else
                        {
                            await SendToUserAsync(userName, $"Switched to DIRECT chat with '{targetFromAt}', but they are not online. Messages will only be delivered when they are connected. Type '@group' or '/group' to go back.", isSystem: true);
                        }
                        continue;
                    }
                }

                if (mode.Mode == ChatModeType.Direct && input.StartsWith("@") && input.Length > 1 && !input.Contains(' '))
                {
                    var targetFromAt = input[1..];
                    if (!string.Equals(targetFromAt, "group", StringComparison.OrdinalIgnoreCase))
                    {
                        mode.Mode = ChatModeType.Direct;
                        mode.TargetUser = targetFromAt;
                        if (_clients.ContainsKey(targetFromAt))
                        {
                            await SendToUserAsync(userName, $"Switched to DIRECT chat with '{targetFromAt}'. Type '@group' or '/group' to return to group chat.", isSystem: true);
                        }
                        else
                        {
                            await SendToUserAsync(userName, $"Switched to DIRECT chat with '{targetFromAt}', but they are not online. Messages will only be delivered when they are connected. Type '@group' or '/group' to go back.", isSystem: true);
                        }
                        continue;
                    }
                }

                if (mode.Mode == ChatModeType.Group)
                {
                    await BroadcastMessageAsync(message.Content, userName);
                }
                else if (mode.Mode == ChatModeType.Direct)
                {
                    var targetUser = mode.TargetUser;
                    if (string.IsNullOrWhiteSpace(targetUser))
                    {
                        await SendToUserAsync(userName, "No target user set. Type '/group' or '/dm username'.", isSystem: true);
                        continue;
                    }

                    await SendPrivateMessageAsync(userName, targetUser, message.Content);
                }
            }
        }

        private async Task DisconnectUserAsync(string? userName, TcpClient client)
        {
            if (userName != null)
            {
                _clients.TryRemove(userName, out _);
                _clientModes.TryRemove(userName, out _);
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

        private async Task SendToUserAsync(string userName, string message, bool isSystem = false)
        {
            if (_clients.TryGetValue(userName, out var tuple))
            {
                try
                {
                    await tuple.Writer.WriteLineAsync(JsonSerializer.Serialize(new Message
                    {
                        Content = message,
                        IsSystem = isSystem
                    }));
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error sending message to {userName}: {ex.Message}");
                }
            }
        }

        private async Task SendPrivateMessageAsync(string sender, string targetUser, string message)
        {
            var formattedForTarget = $"{sender} → you: {message}";
            var formattedForSender = $"you → {targetUser}: {message}";

            // Send to target if online
            if (_clients.TryGetValue(targetUser, out var targetTuple))
            {
                try
                {
                    await targetTuple.Writer.WriteLineAsync(JsonSerializer.Serialize(new Message
                    {
                        Content = formattedForTarget,
                        TargetUser = sender,
                        IsSystem = false,
                        Sender = sender
                    }));
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error sending private message to {targetUser}: {ex.Message}");
                }
            }
            else
            {
                await SendToUserAsync(sender, $"User '{targetUser}' is not online.", isSystem: true);
            }

            await SendToUserAsync(sender, formattedForSender, isSystem: false);
        }
    }
}
