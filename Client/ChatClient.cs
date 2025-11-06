using Common;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Client
{
    internal class ChatClient
    {
        private readonly string _serverIp;
        private readonly int _serverPort;
        private TcpClient? _client;
        private StreamWriter? _writer;
        private StreamReader? _reader;

        public ChatClient(string serverIp, int serverPort)
        {
            _serverIp = serverIp;
            _serverPort = serverPort;
        }

        public async Task StartAsync()
        {
            Console.Write("Enter your username: ");
            string? userName = Console.ReadLine();
            if (string.IsNullOrWhiteSpace(userName))
            {
                Console.WriteLine("Username cannot be empty.");
                return;
            }

            try
            {
                _client = new TcpClient();

                var connectTask = _client.ConnectAsync(_serverIp, _serverPort);
                if (await Task.WhenAny(connectTask, Task.Delay(5000)) != connectTask)
                {
                    Console.WriteLine("Connection timed out.");
                    return;
                }

                Console.WriteLine("Connected to server!");

                var stream = _client.GetStream();
                _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
                _reader = new StreamReader(stream, new UTF8Encoding(false));

                // Introduce ourselves to the server (username as plain line)
                await _writer.WriteLineAsync(userName);

                // Start receiving and sending
                var receiveTask = ReceiveMessagesAsync();
                var sendTask = SendMessagesAsync();

                await Task.WhenAny(receiveTask, sendTask);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error: {ex.Message}");
            }
            finally
            {
                _client?.Close();
                Console.WriteLine("Disconnected from server.");
            }
        }

        private async Task ReceiveMessagesAsync()
        {
            if (_reader == null) return;

            try
            {
                while (true)
                {
                    string? line = await _reader.ReadLineAsync();
                    if (line == null)
                    {
                        Console.WriteLine("Connection to the server lost.");
                        return;
                    }

                    var message = JsonSerializer.Deserialize<Message>(line);
                    if (message != null)
                    {
                        if (message.IsSystem)
                        {
                            Console.ForegroundColor = ConsoleColor.Yellow;
                            Console.WriteLine($"[System]: {message.Content}");
                            Console.ResetColor();
                        }
                        else
                        {
                            Console.WriteLine(message.Content);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error receiving messages: {ex.Message}");
            }
            finally
            {
                Console.WriteLine("Disconnected. You can restart the client to reconnect.");
            }
        }

        private async Task SendMessagesAsync()
        {
            if (_writer == null) return;

            try
            {
                while (true)
                {
                    string? messageContent = Console.ReadLine();
                    if (string.IsNullOrWhiteSpace(messageContent)) continue;

                    await HandleInputAsync(messageContent);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error sending messages: {ex.Message}");
            }
        }

        private async Task HandleInputAsync(string input)
        {
            if (_writer == null) return;

            // No commands — every input is a normal chat message
            await _writer.WriteLineAsync(JsonSerializer.Serialize(new Message
            {
                Content = input
            }));
        }
    }
}
