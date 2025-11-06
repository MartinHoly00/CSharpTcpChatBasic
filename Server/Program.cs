// See https://aka.ms/new-console-template for more information
using Server;

ChatServer server = new(6464);
server.StartAsync().Wait();