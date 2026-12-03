using KoopApp.Domain;

namespace KoopApp.Domain.Tests;

public class DomainProjectTests
{
    // Yer tutucu: Domain katmanı referansının çalıştığını doğrular.
    // Hakediş hesabı yazıldığında gerçek testler buraya eklenecek.
    [Fact]
    public void DomainAssembly_IsReferenceable()
    {
        Assert.Equal("KoopApp.Domain", typeof(DomainAssemblyMarker).Assembly.GetName().Name);
    }
}
