using NUnit.Framework;
using RepairDesk.Domain;
using RepairDesk.Services;

namespace RepairDesk.Tests;

public sealed class DomainUnitTests
{
    [Test]
    public void EmptyOrderHasZeroTotal()
    {
        var order = new RepairOrder();

        Assert.That(order.Total, Is.Zero);
    }

    [Test]
    public void TotalUsesTheSavedUnitPriceAndQuantity()
    {
        var order = new RepairOrder
        {
            Works = [new RepairWork { Price = 500m }],
            Parts = [new PartUsage { Quantity = 2, UnitPrice = 200m, SparePart = new SparePart { Price = 350m } }]
        };

        Assert.That(order.Total, Is.EqualTo(900m));
    }

    [Test]
    public void RequireRejectsRoleOutsideTheAllowedList()
    {
        var access = new AccessService { CurrentRole = UserRole.Technician };

        Assert.Throws<InvalidOperationException>(() => access.Require(UserRole.Receptionist, UserRole.Administrator));
        Assert.DoesNotThrow(() => access.Require(UserRole.Technician, UserRole.Administrator));
    }
}
