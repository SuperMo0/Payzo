namespace Payzo.Server.Modules.Banks.Connections;

/// <summary>Every bank that Payzo can reach, whatever the connection behind it.</summary>
internal sealed class BankConnections(IEnumerable<IBankConnection> connections)
{
    private readonly Dictionary<string, (IBankConnection Connection, Bank Bank)> _banks = (
        from connection in connections
        from bank in connection.Banks
        select (connection, bank)).ToDictionary(one => one.bank.Id);

    public IEnumerable<Bank> Banks => _banks.Values.Select(one => one.Bank);

    public IBankConnection? FindConnection(string id) => connections.SingleOrDefault(connection => connection.Id == id);

    public (IBankConnection Connection, Bank Bank)? Find(string id) => _banks.TryGetValue(id, out var found) ? found : null;
}
