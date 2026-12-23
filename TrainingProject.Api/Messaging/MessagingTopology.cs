namespace TrainingProject.Api.Messaging;

public static class MessagingTopology
{
    public const string TopicName = "training-events";

    public const string ResultNotificationSubscription = "training-result-notification";
    public const string CertificateSubscription = "training-certificate";

    public static readonly string[] Subscriptions =
    {
        ResultNotificationSubscription,
        CertificateSubscription
    };
}
