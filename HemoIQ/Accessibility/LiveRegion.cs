using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Data;

namespace HemoIQ.Accessibility
{
    /// <summary>
    /// Makes a text element a UI Automation live region (#41): screen readers (Narrator, NVDA, JAWS)
    /// read its new text when it changes, without moving focus. Used for the status bar, the alert
    /// button and the busy indicator. The text binding needs NotifyOnTargetUpdated=True:
    /// <c>Text="{Binding StatusText, NotifyOnTargetUpdated=True}" a11y:LiveRegion.Setting="Polite"</c>.
    /// </summary>
    public static class LiveRegion
    {
        public static readonly DependencyProperty SettingProperty = DependencyProperty.RegisterAttached(
            "Setting", typeof(AutomationLiveSetting), typeof(LiveRegion),
            new PropertyMetadata(AutomationLiveSetting.Off, OnSettingChanged));

        public static AutomationLiveSetting GetSetting(DependencyObject d) => (AutomationLiveSetting)d.GetValue(SettingProperty);

        public static void SetSetting(DependencyObject d, AutomationLiveSetting value) => d.SetValue(SettingProperty, value);

        private static void OnSettingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not UIElement element) return;
            AutomationProperties.SetLiveSetting(element, (AutomationLiveSetting)e.NewValue);
            element.RemoveHandler(Binding.TargetUpdatedEvent, new System.EventHandler<DataTransferEventArgs>(OnTargetUpdated));
            if ((AutomationLiveSetting)e.NewValue != AutomationLiveSetting.Off)
                element.AddHandler(Binding.TargetUpdatedEvent, new System.EventHandler<DataTransferEventArgs>(OnTargetUpdated));
        }

        private static void OnTargetUpdated(object? sender, DataTransferEventArgs e)
        {
            if (sender is UIElement element) Announce(element);
        }

        /// <summary>Raises LiveRegionChanged for the element; returns false when no automation peer exists.</summary>
        public static bool Announce(UIElement element)
        {
            var peer = UIElementAutomationPeer.FromElement(element) ?? UIElementAutomationPeer.CreatePeerForElement(element);
            if (peer == null) return false;
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            return true;
        }
    }
}
