namespace Undertow.Stores
{
    public enum StoreDebitResult
    {
        Invalid, Unavailable, Declined, InProgress, Applied, AlreadyApplied
    }

    /// <summary>One local inventory operation. Keep the same ticket when retrying this operation.</summary>
    public sealed class StoreDebit
    {
        internal readonly BoatStores Owner;
        internal readonly StoreStack Stack;
        internal readonly int Quantity;
        internal StoreDebitResult? Result;

        internal StoreDebit(BoatStores owner, StoreStack stack, int quantity)
        {
            Owner = owner;
            Stack = stack;
            Quantity = quantity;
        }
    }
}
