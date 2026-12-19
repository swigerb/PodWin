namespace PodWin.Presentation;

public enum ContainerInventoryState { Unknown, Loading, Ready, Failed, Stale }

public enum InventoryStaleReason { ReadFailed, ImagePull, ImageLoad }
