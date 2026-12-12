// The app uses both WPF and Windows Forms (the tray icon). Both define Application,
// UserControl and MessageBox, so the WPF types are pinned here for every file.
global using Application = System.Windows.Application;
global using UserControl = System.Windows.Controls.UserControl;
global using MessageBox = System.Windows.MessageBox;
