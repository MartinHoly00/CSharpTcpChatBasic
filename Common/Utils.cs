using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Common
{
    public static class Utils
    {
        public static string GetLocalIPAddress()
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus == OperationalStatus.Up && ni.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                {
                    var ipProperties = ni.GetIPProperties();
                    var ipv4 = ipProperties.UnicastAddresses
                        .FirstOrDefault(ip => ip.Address.AddressFamily == AddressFamily.InterNetwork);

                    if (ipv4 != null)
                    {
                        return ipv4.Address.ToString();
                    }
                }
            }

            throw new Exception("No active network adapters with an IPv4 address found!");
        }
    }
}
