using UIKit;

namespace LuciaMemberApp.Platforms.iOS;

/// <summary>Takes one photo with the system camera and returns it as JPEG, or null if the member cancels.</summary>
public static class PhoneCamera
{
    public static bool IsAvailable => UIImagePickerController.IsSourceTypeAvailable(UIImagePickerControllerSourceType.Camera);

    public static Task<byte[]?> TakePhotoAsync()
    {
        var done = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!IsAvailable || TopController() is not { } presenter)
        {
            done.SetResult(null);
            return done.Task;
        }
        var picker = new UIImagePickerController { SourceType = UIImagePickerControllerSourceType.Camera, MediaTypes = ["public.image"] };
        picker.FinishedPickingMedia += (_, e) =>
        {
            done.TrySetResult(e.OriginalImage?.AsJPEG(0.85f)?.ToArray());
            picker.DismissViewController(true, null!);
        };
        picker.Canceled += (_, _) =>
        {
            done.TrySetResult(null);
            picker.DismissViewController(true, null!);
        };
        presenter.PresentViewController(picker, true, null!);
        return done.Task;
    }

    private static UIViewController? TopController()
    {
        var window = UIApplication.SharedApplication.ConnectedScenes.ToArray().OfType<UIWindowScene>()
            .SelectMany(scene => scene.Windows).FirstOrDefault(w => w.IsKeyWindow);
        var controller = window?.RootViewController;
        while (controller?.PresentedViewController is { } presented)
        {
            controller = presented;
        }
        return controller;
    }
}
