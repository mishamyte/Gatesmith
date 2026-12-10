namespace Gatesmith.App.Tests;

using System.Reflection;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Gatesmith.App.ViewModels;

/// <summary>
/// What a view can call lets errors out (see <c>FromView</c>): a public setter only posts its work, and a command is
/// async. A view model added later is checked too.
/// </summary>
public sealed class ViewModelTests
{
    public static TheoryData<Type> ViewModels => new(
        typeof(MainViewModel).Assembly.GetTypes()
            .Where(t => t.IsPublic && t.Namespace == typeof(MainViewModel).Namespace));

    [Theory]
    [MemberData(nameof(ViewModels))]
    public void A_public_setter_only_posts_its_work(Type type)
    {
        var apply = typeof(FromView).GetMethod(nameof(FromView.Apply))!;
        foreach (var property in Properties(type).Where(p => p.SetMethod is { IsPublic: true }))
        {
            Assert.True(Calls(property.SetMethod!, apply), $"{type.Name}.{property.Name}: call FromView.Apply");
        }
    }

    [Theory]
    [MemberData(nameof(ViewModels))]
    public void A_command_is_async(Type type)
    {
        foreach (var property in Properties(type).Where(p => typeof(ICommand).IsAssignableFrom(p.PropertyType)))
        {
            Assert.True(
                typeof(IAsyncRelayCommand).IsAssignableFrom(property.PropertyType),
                $"{type.Name}.{property.Name}: make its method async");
        }
    }

    private static IEnumerable<PropertyInfo> Properties(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

    /// <summary>Whether <paramref name="method"/>'s body has a call to <paramref name="target"/>.</summary>
    private static bool Calls(MethodInfo method, MethodInfo target)
    {
        const byte call = 0x28;
        var il = method.GetMethodBody()?.GetILAsByteArray() ?? [];
        for (var i = 0; i + 4 < il.Length; i++)
        {
            try
            {
                if (il[i] == call && method.Module.ResolveMethod(BitConverter.ToInt32(il, i + 1)) == target)
                {
                    return true;
                }
            }
            catch (ArgumentException)
            {
                // Not a call's operand: a byte of another instruction that happens to be 0x28.
            }
        }

        return false;
    }
}
