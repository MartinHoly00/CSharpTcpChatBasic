// See https://aka.ms/new-console-template for more information
using Client;

ChatClient client = new("10.7.2.156", 6464);
client.StartAsync().Wait();
