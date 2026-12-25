using System;
using System.Windows.Data;
using System.Windows.Markup;

namespace HemoIQ.Localization
{
    /// <summary>
    /// {loc:Str Key}: a user-interface string from Resources/Strings.resx (#40). It is a one-way binding
    /// to <see cref="LocalizedStrings.Instance"/>, so it also works in style setters and follows a
    /// language change without reopening the window.
    /// </summary>
    [MarkupExtensionReturnType(typeof(object))]
    public sealed class StrExtension : MarkupExtension
    {
        public StrExtension() { }

        public StrExtension(string key) => Key = key;

        [ConstructorArgument("key")]
        public string Key { get; set; } = "";

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            var binding = new Binding("[" + Key + "]") { Source = LocalizedStrings.Instance, Mode = BindingMode.OneWay };
            return binding.ProvideValue(serviceProvider);
        }
    }
}
