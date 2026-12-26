namespace TrainingProject.Tests.Integration.Infrastructure;

[CollectionDefinition("AuthTests")]
public class AuthTestsCollection : ICollectionFixture<CustomWebApplicationFactory>
{
}

[CollectionDefinition("TrainingTests")]
public class TrainingTestsCollection : ICollectionFixture<CustomWebApplicationFactory>
{
}

[CollectionDefinition("AdminTests")]
public class AdminTestsCollection : ICollectionFixture<CustomWebApplicationFactory>
{
}
